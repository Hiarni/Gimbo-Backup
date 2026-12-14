using System.Text.Json.Serialization;

namespace GimboBackup.Core.Repo;

/// <summary>
/// JSON aller Formate des Sicherungsspeichers über den Source Generator: läuft ohne Reflection, auch in der
/// Rettungsumgebung (NativeAOT). Benutzung: <c>JsonSerializer.Serialize(m, GimboJson.Default.SnapshotManifest)</c>.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(SnapshotManifest))]
[JsonSerializable(typeof(RepoConfig))]
[JsonSerializable(typeof(RepoLockInfo))]
[JsonSerializable(typeof(VerifyState))]
[JsonSerializable(typeof(RetentionPolicy))]
public partial class GimboJson : JsonSerializerContext;

/// <summary>Inhalt von gimbo-repo.json.</summary>
public sealed class RepoConfig
{
    public int Format { get; set; } = RepoFormat.Version;

    public string RepoId { get; set; } = "";

    public DateTime Created { get; set; }

    /// <summary>0 schnell (zstd 1), 1 normal (zstd 3), 2 stark (zstd 9).</summary>
    public int Compression { get; set; } = 1;

    public long PackSize { get; set; } = RepoFormat.DefaultPackSize;

    /// <summary>Seed des Inhaltsschlüssels als Hex (nur ohne Verschlüsselung; sonst im verpackten Schlüssel).</summary>
    public string? HashSeed { get; set; }

    public RepoEncryption? Encryption { get; set; }
}

/// <summary>Verpackter Hauptschlüssel (alles Base64).</summary>
public sealed class RepoEncryption
{
    public string Cipher { get; set; } = "AES-256-GCM";

    public string Kdf { get; set; } = "PBKDF2-SHA256";

    public int Iterations { get; set; }

    public string Salt { get; set; } = "";

    public string Nonce { get; set; } = "";

    public string WrappedKey { get; set; } = "";

    /// <summary>GCM-Tag: zugleich der Prüfwert für das Kennwort.</summary>
    public string Tag { get; set; } = "";
}

/// <summary>Inhalt der Sperrdatei.</summary>
public sealed class RepoLockInfo
{
    public string Machine { get; set; } = "";

    public int ProcessId { get; set; }

    public DateTime ProcessStart { get; set; }

    public string User { get; set; } = "";

    public string Purpose { get; set; } = "";

    public DateTime Created { get; set; }
}

/// <summary>Stand der vollständigen Prüfung (verified.json).</summary>
public sealed class VerifyState
{
    /// <summary>Letzte Prüfung über alle Stände (null = noch keine; Prüfungen nur des Neuen ändern sie nicht).</summary>
    public DateTime? LastFullVerify { get; set; }

    /// <summary>Packs, deren benötigte Blöcke vollständig gelesen und fehlerfrei waren.</summary>
    public List<string> VerifiedPacks { get; set; } = new();

    /// <summary>Als beschädigt aus dem Index genommene Blöcke, die ein Stand noch braucht: Aufräumen meldet sie als verloren
    /// statt als Indexschaden (sonst bräche jedes Aufräumen ab, solange der alte Stand bleibt).</summary>
    public List<ChunkId> LostChunks { get; set; } = new();
}
