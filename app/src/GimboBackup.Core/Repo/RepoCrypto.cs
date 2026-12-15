using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Repo;

/// <summary>Schlüsselmaterial einer geöffneten Sicherung.</summary>
internal sealed class RepoKeys
{
    /// <summary>Seed für den Inhaltsschlüssel (XxHash128). Bei Verschlüsselung geheim, sonst nur zufällig.</summary>
    public required long HashSeed { get; init; }

    /// <summary>AES-256-Schlüssel für alle Daten; null = unverschlüsselt.</summary>
    public byte[]? DataKey { get; init; }

    public bool Encrypted => DataKey != null;
}

/// <summary>
/// Verschlüsselung: Ein zufälliger Hauptschlüssel (32 Byte) plus Hash-Seed (8 Byte) wird mit einem aus dem Kennwort
/// abgeleiteten Schlüssel (PBKDF2-SHA256) per AES-256-GCM verpackt. Kennwort ändern = nur neu verpacken.
/// Daten: AES-256-GCM mit zufälliger 96-Bit-Nonce je Eintrag (sicher bis weit über 2^32 Einträge hinaus nicht erreicht).
/// </summary>
internal static class RepoCrypto
{
    public const int KeySize = 32;
    public const int SaltSize = 32;
    public const int NonceSize = 12;
    public const int TagSize = 16;
    public const int Overhead = NonceSize + TagSize;
    public const int DefaultIterations = 600_000;

    public const ushort KindManifest = 1;
    public const ushort KindVerifyState = 3;

    private const int EnvelopeHeader = 12;

    // AesGcm ist nicht für gleichzeitige Nutzung gedacht: je Thread eine Instanz.
    [ThreadStatic] private static AesGcm? t_gcm;
    [ThreadStatic] private static byte[]? t_gcmKey;

    private static AesGcm Gcm(byte[] key)
    {
        if (t_gcm == null || !ReferenceEquals(t_gcmKey, key))
        {
            t_gcm?.Dispose();
            t_gcm = new AesGcm(key, TagSize);
            t_gcmKey = key;
        }
        return t_gcm;
    }

    public static byte[] DeriveKek(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC)), salt, iterations,
            HashAlgorithmName.SHA256, KeySize);

    /// <summary>Schreibt Nonce + Chiffrat + Tag nach <paramref name="dest"/> (Länge plain + <see cref="Overhead"/>).</summary>
    public static void Encrypt(byte[] key, ReadOnlySpan<byte> plain, ReadOnlySpan<byte> aad, Span<byte> dest)
    {
        var nonce = dest[..NonceSize];
        RandomNumberGenerator.Fill(nonce);
        Gcm(key).Encrypt(nonce, plain, dest.Slice(NonceSize, plain.Length), dest.Slice(NonceSize + plain.Length, TagSize), aad);
    }

    /// <summary>Entschlüsselt Nonce + Chiffrat + Tag; false, wenn die Daten verändert wurden oder der Schlüssel falsch ist.</summary>
    public static bool TryDecrypt(byte[] key, ReadOnlySpan<byte> sealedData, ReadOnlySpan<byte> aad, Span<byte> plain)
    {
        if (sealedData.Length < Overhead) return false;
        int n = sealedData.Length - Overhead;
        try
        {
            Gcm(key).Decrypt(sealedData[..NonceSize], sealedData.Slice(NonceSize, n), sealedData[^TagSize..], plain[..n], aad);
            return true;
        }
        catch (AuthenticationTagMismatchException)
        {
            plain[..n].Clear();
            return false;
        }
    }

    public static bool IsEnvelope(ReadOnlySpan<byte> data) =>
        data.Length >= EnvelopeHeader && data[..8].SequenceEqual(RepoFormat.EnvelopeMagic);

    /// <summary>Umschlag für verschlüsselte Einzeldateien: „GIMBOENC“, Version u16, Art u16, Nonce, Chiffrat, Tag.</summary>
    public static byte[] SealEnvelope(byte[] key, ushort kind, ReadOnlySpan<byte> plain)
    {
        var file = new byte[EnvelopeHeader + Overhead + plain.Length];
        RepoFormat.EnvelopeMagic.CopyTo(file);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(8), RepoFormat.Version);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(10), kind);
        Encrypt(key, plain, file.AsSpan(0, EnvelopeHeader), file.AsSpan(EnvelopeHeader));
        return file;
    }

    public static byte[] OpenEnvelope(byte[] key, ushort kind, ReadOnlySpan<byte> file)
    {
        if (!IsEnvelope(file) || file.Length < EnvelopeHeader + Overhead)
            throw new InvalidDataException(L.T("Kein verschlüsselter Umschlag", "Not an encrypted envelope"));
        if (BinaryPrimitives.ReadUInt16LittleEndian(file[8..]) != RepoFormat.Version || BinaryPrimitives.ReadUInt16LittleEndian(file[10..]) != kind)
            throw new InvalidDataException(L.T("Unerwartete Art oder Version des Umschlags", "Unexpected envelope kind or version"));
        var plain = new byte[file.Length - EnvelopeHeader - Overhead];
        if (!TryDecrypt(key, file[EnvelopeHeader..], file[..EnvelopeHeader], plain))
            throw new InvalidDataException(L.T("Verschlüsselte Daten wurden verändert", "Encrypted data was modified"));
        return plain;
    }

    private static byte[] WrapAad(string repoId) => Encoding.UTF8.GetBytes("gimbo-repo-key-v1:" + repoId);

    /// <summary>Neuer Hauptschlüssel und Seed, verpackt mit dem Kennwort.</summary>
    public static RepoEncryption Create(string password, string repoId, int iterations, out RepoKeys keys)
    {
        var dataKey = RandomNumberGenerator.GetBytes(KeySize);
        long seed = BinaryPrimitives.ReadInt64LittleEndian(RandomNumberGenerator.GetBytes(8));
        keys = new RepoKeys { HashSeed = seed, DataKey = dataKey };
        return Wrap(keys, password, repoId, iterations);
    }

    public static RepoEncryption Wrap(RepoKeys keys, string password, string repoId, int iterations)
    {
        var material = new byte[KeySize + 8];
        keys.DataKey!.CopyTo(material, 0);
        BinaryPrimitives.WriteInt64LittleEndian(material.AsSpan(KeySize), keys.HashSeed);
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var kek = DeriveKek(password, salt, iterations);
        var sealedKey = new byte[material.Length + Overhead];
        using (var gcm = new AesGcm(kek, TagSize))
        {
            RandomNumberGenerator.Fill(sealedKey.AsSpan(0, NonceSize));
            gcm.Encrypt(sealedKey.AsSpan(0, NonceSize), material, sealedKey.AsSpan(NonceSize, material.Length),
                sealedKey.AsSpan(NonceSize + material.Length, TagSize), WrapAad(repoId));
        }
        CryptographicOperations.ZeroMemory(material);
        CryptographicOperations.ZeroMemory(kek);
        return new RepoEncryption
        {
            Iterations = iterations,
            Salt = Convert.ToBase64String(salt),
            Nonce = Convert.ToBase64String(sealedKey, 0, NonceSize),
            WrappedKey = Convert.ToBase64String(sealedKey, NonceSize, material.Length),
            Tag = Convert.ToBase64String(sealedKey, NonceSize + material.Length, TagSize),
        };
    }

    /// <summary>Hauptschlüssel mit dem Kennwort auspacken. Falsches Kennwort → <see cref="WrongPasswordException"/>.</summary>
    public static RepoKeys Unlock(RepoEncryption enc, string password, string repoId)
    {
        byte[] salt, nonce, wrapped, tag;
        try
        {
            salt = Convert.FromBase64String(enc.Salt);
            nonce = Convert.FromBase64String(enc.Nonce);
            wrapped = Convert.FromBase64String(enc.WrappedKey);
            tag = Convert.FromBase64String(enc.Tag);
        }
        catch (FormatException ex)
        {
            throw new RepoCorruptException(L.T("Schlüsseldaten der Sicherung sind beschädigt.", "The backup's key data is damaged."), ex);
        }
        // mehr als 10 Mio. Runden: beschädigt oder untergeschoben (das Entsperren hinge sonst stunden- bis tagelang)
        if (enc.Iterations is < 1 or > 10_000_000 || salt.Length < 16 || nonce.Length != NonceSize || tag.Length != TagSize || wrapped.Length != KeySize + 8
            || !string.Equals(enc.Cipher, "AES-256-GCM", StringComparison.Ordinal) || !string.Equals(enc.Kdf, "PBKDF2-SHA256", StringComparison.Ordinal))
            throw new RepoCorruptException(L.T("Schlüsseldaten der Sicherung sind beschädigt oder unbekannt.", "The backup's key data is damaged or unknown."));

        var kek = DeriveKek(password, salt, enc.Iterations);
        var material = new byte[wrapped.Length];
        try
        {
            using var gcm = new AesGcm(kek, TagSize);
            gcm.Decrypt(nonce, wrapped, tag, material, WrapAad(repoId));
        }
        catch (AuthenticationTagMismatchException)
        {
            throw new WrongPasswordException(L.T("Das Kennwort ist falsch.", "The password is wrong."));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
        var keys = new RepoKeys { DataKey = material[..KeySize], HashSeed = BinaryPrimitives.ReadInt64LittleEndian(material.AsSpan(KeySize)) };
        CryptographicOperations.ZeroMemory(material);
        return keys;
    }
}
