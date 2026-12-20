using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GimboBackup.Core.Runs;
using Microsoft.Win32.SafeHandles;

namespace GimboBackup.Core.Sync;

/// <summary>
/// Gemeinsame Bandbreitenbremse (Token-Bucket) für alle Kopier-Threads. Schulden sind erlaubt: wer über das Budget kommt,
/// wartet entsprechend lange, dadurch stimmt der Durchschnitt auch bei großen Blöcken.
/// </summary>
public sealed class RateLimiter
{
    private readonly object _lock = new();
    private readonly long _bytesPerSecond;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _tokens;
    private double _last;

    public RateLimiter(long bytesPerSecond)
    {
        _bytesPerSecond = bytesPerSecond;
        _tokens = bytesPerSecond / 4.0; // kleiner Start-Vorrat, aber kein voller Sekunden-Schub
    }

    public long BytesPerSecond => _bytesPerSecond;

    /// <summary>Bytes verbrauchen; blockiert, bis sie im Rahmen der Grenze liegen.</summary>
    public void Consume(long bytes, CancellationToken ct)
    {
        if (_bytesPerSecond <= 0 || bytes <= 0) return;
        double waitSeconds;
        lock (_lock)
        {
            double now = _clock.Elapsed.TotalSeconds;
            _tokens = Math.Min(_bytesPerSecond, _tokens + (now - _last) * _bytesPerSecond);
            _last = now;
            _tokens -= bytes;
            waitSeconds = _tokens < 0 ? -_tokens / _bytesPerSecond : 0;
        }
        if (waitSeconds > 0) ct.WaitHandle.WaitOne(TimeSpan.FromSeconds(Math.Min(waitSeconds, 30)));
    }
}

/// <summary>Kopieren über CopyFile2: nutzt serverseitiges Kopieren im Netzwerk und Block-Klonen (ReFS/Dev Drive).</summary>
internal static unsafe class FileCopier
{
    /// <summary>Ab dieser Größe ohne Dateicache kopieren (sonst verdrängt eine riesige Datei alles andere aus dem Cache).</summary>
    public const long NoBufferingThreshold = 256L * 1024 * 1024;

    internal sealed class Context
    {
        public CancellationToken Ct;
        public PauseGate? Pause;
        public RateLimiter? Limiter;
        public Action<long>? OnBytes;
        public long Reported;
        public Exception? CallbackError;

        /// <summary>Erstellzeit für die Kopie (0 = nicht setzen); CopyFile2 übernimmt nur Änderungszeit und Attribute.</summary>
        public long CreateTicks;

        /// <summary>Erstellzeit wurde schon über das Ziel-Handle der Kopie gesetzt (spart ein weiteres Öffnen).</summary>
        public bool CreationSet;

        /// <summary>Win32-Fehler beim Auf-die-Platte-Schreiben der Kopie (0 = keiner).</summary>
        public int FlushError;

        /// <summary>Gebündelt auf die Platte bringen (null = jede Datei für sich).</summary>
        public VolumeFlusher? Flusher;

        /// <summary>
        /// Griff der Kopie (gleiche Rechte wie der von CopyFile2), über das Kopieren hinaus offen: für das gebündelte Leeren und
        /// danach zum Setzen der Zeiten und Umbenennen ohne erneutes Öffnen. Mit <see cref="KeepOpen"/> gehört er nach Erfolg dem
        /// Aufrufer, sonst schließt ihn <see cref="Copy"/> (0 = keiner).
        /// </summary>
        public nint Held;

        /// <summary>Griff der Kopie nach Erfolg offen lassen (<see cref="Held"/>).</summary>
        public bool KeepOpen;

        /// <summary>Wo die Quelle laut Plan liegt (\\?\-Pfad ohne Verknüpfungen); null = ungeprüft bzw. schon geprüft.</summary>
        public string? SourceAt;

        /// <summary>Quelle lag woanders (ein Ordner auf dem Weg wurde gegen eine Verknüpfung getauscht): abgebrochen, bevor gelesen wurde.</summary>
        public bool Redirected;
    }

    /// <summary>Kopiert; liefert 0 oder einen Win32-Fehlercode (ERROR_REQUEST_ABORTED bei Abbruch).</summary>
    public static int Copy(string sourceLong, string destLong, long size, Context ctx)
    {
        uint flags = SyncNative.COPY_FILE_FAIL_IF_EXISTS | SyncNative.COPY_FILE_ALLOW_DECRYPTED_DESTINATION;
        if (size >= NoBufferingThreshold) flags |= SyncNative.COPY_FILE_NO_BUFFERING;
        var handle = GCHandle.Alloc(ctx);
        bool ok = false;
        try
        {
            var p = new SyncNative.CopyFile2ExtendedParameters
            {
                Size = (uint)sizeof(SyncNative.CopyFile2ExtendedParameters),
                CopyFlags = flags,
                Cancel = null,
                ProgressRoutine = &Progress,
                CallbackContext = GCHandle.ToIntPtr(handle),
            };
            int hr = SyncNative.CopyFile2(sourceLong, destLong, &p);
            // erst danach umbenennen lassen: die Daten müssen vorher auf der Platte sein (offener Griff: sicher im Leeren enthalten)
            if (hr >= 0 && ctx.Flusher != null && ctx.Held != 0 && !ctx.Redirected && ctx.FlushError == 0) ctx.FlushError = ctx.Flusher.Flush(ctx.Held);
            if (hr >= 0 && ctx.SourceAt is { } at)
            {
                // kein Start-Aufruf (serverseitiges Kopieren, ODX, Block-Klonen): danach am Pfad prüfen, was gelesen wurde
                // shortcut: ein Tausch hin und vor dieser Prüfung wieder zurück bliebe unbemerkt, am Griff prüfen, falls CopyFile2 dort einen liefert
                using var src = SyncNative.CreateFile(sourceLong, 0x80 /* FILE_READ_ATTRIBUTES */, SyncNative.FILE_SHARE_ALL, 0, SyncNative.OPEN_EXISTING, SyncNative.FILE_FLAG_BACKUP_SEMANTICS, 0);
                // nicht zu öffnen (Quelle inzwischen weg, gesperrt): der echte Fehler, keine Verknüpfung
                if (src.IsInvalid) return Marshal.GetLastPInvokeError();
                if (!Util.RedirectionGuard.IsAt(src, at)) ctx.Redirected = true;
            }
            if (ctx.Redirected) return SyncNative.ERROR_REQUEST_ABORTED;
            if (ctx.FlushError != 0) return ctx.FlushError;
            if (hr >= 0)
            {
                // Rest für Fortschritt und Bremse nachtragen (kleine Dateien melden nicht immer Blöcke)
                long rest = size - ctx.Reported;
                if (rest > 0)
                {
                    ctx.Reported = size;
                    ctx.OnBytes?.Invoke(rest);
                    ctx.Limiter?.Consume(rest, ctx.Ct);
                }
                ok = true;
                return 0;
            }
            return SyncNative.Win32FromHResult(hr);
        }
        finally
        {
            if ((!ok || !ctx.KeepOpen) && ctx.Held != 0)
            {
                SyncNative.CloseHandle(ctx.Held);
                ctx.Held = 0;
            }
            handle.Free();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Progress(SyncNative.CopyFile2Message* msg, nint context)
    {
        Context? ctx = null;
        try
        {
            ctx = (Context)GCHandle.FromIntPtr(context).Target!;
            if (ctx.Ct.IsCancellationRequested) return SyncNative.COPYFILE2_PROGRESS_CANCEL;
            if (msg->Type == SyncNative.COPYFILE2_CALLBACK_STREAM_STARTED && msg->StreamNumber == 1 && ctx.SourceAt is { } at)
            {
                // am Griff, den CopyFile2 liest: Gimbo liest mit vollen Rechten, eine getauschte Verknüpfung brächte sonst fremde Dateien ins Ziel
                using var src = new SafeFileHandle(msg->SourceFile, ownsHandle: false);
                if (!Util.RedirectionGuard.IsAt(src, at))
                {
                    ctx.Redirected = true;
                    return SyncNative.COPYFILE2_PROGRESS_CANCEL;
                }
                ctx.SourceAt = null;
            }
            else if (msg->Type == SyncNative.COPYFILE2_CALLBACK_STREAM_FINISHED && msg->StreamNumber == 1 && msg->DestinationFile != 0)
            {
                // Daten auf die Platte zwingen, bevor die Zwischendatei umbenannt wird: sonst kann nach Stromausfall das Ziel
                // mit richtiger Größe und Zeit, aber Nullen dastehen – und wird nie mehr repariert. Gebündelt: Griff offen
                // halten, geleert wird nach dem Kopieren mit den anderen fertigen Kopien zusammen
                if (!SyncNative.DuplicateHandle(-1, msg->DestinationFile, -1, out ctx.Held, 0, false, 2 /* DUPLICATE_SAME_ACCESS */)) ctx.Held = 0;
                if (ctx.Flusher == null || ctx.Held == 0)
                {
                    int err = VolumeFlusher.FlushOne(msg->DestinationFile);
                    if (err != 0)
                    {
                        ctx.FlushError = err;
                        return SyncNative.COPYFILE2_PROGRESS_CANCEL;
                    }
                }
                if (ctx.CreateTicks > SyncNative.FileTimeOffset)
                {
                    // nur die Erstellzeit; 0 in den übrigen Feldern heißt „unverändert“
                    var info = new SyncNative.FileBasicInfo { CreationTime = SyncNative.FileTimeFromTicks(ctx.CreateTicks) };
                    ctx.CreationSet = SyncNative.SetFileInformationByRawHandle(msg->DestinationFile, SyncNative.FileBasicInfoClass, &info, (uint)sizeof(SyncNative.FileBasicInfo));
                }
            }
            else if (msg->Type == SyncNative.COPYFILE2_CALLBACK_CHUNK_FINISHED)
            {
                long total = (long)msg->TotalBytesTransferred;
                long delta = total - ctx.Reported;
                if (delta > 0)
                {
                    ctx.Reported = total;
                    ctx.OnBytes?.Invoke(delta);
                    ctx.Limiter?.Consume(delta, ctx.Ct);
                }
                ctx.Pause?.Wait(ctx.Ct);
            }
            return ctx.Ct.IsCancellationRequested ? SyncNative.COPYFILE2_PROGRESS_CANCEL : SyncNative.COPYFILE2_PROGRESS_CONTINUE;
        }
        catch (Exception ex)
        {
            if (ctx != null && ex is not OperationCanceledException) ctx.CallbackError = ex;
            return SyncNative.COPYFILE2_PROGRESS_CANCEL;
        }
    }

    /// <summary>
    /// Eigene Zwischendatei öffnen, ohne einem Link zu folgen. Der Zielordner kann für Benutzer beschreibbar sein: wer die
    /// Zwischendatei nach dem Kopieren gegen einen symbolischen oder harten Link tauscht, ließe Gimbo mit vollen Rechten Zeiten
    /// oder Berechtigungen einer fremden Datei (etwa eines Dienstprogramms) setzen. Ungültig: Fehlercode in error.
    /// </summary>
    private static SafeFileHandle OpenOwnTemp(string longPath, uint access, uint share, out int error)
    {
        error = 0;
        var h = SyncNative.CreateFile(longPath, access, share, 0, SyncNative.OPEN_EXISTING, SyncNative.FILE_FLAG_BACKUP_SEMANTICS | SyncNative.FILE_FLAG_OPEN_REPARSE_POINT, 0);
        if (h.IsInvalid) error = Marshal.GetLastPInvokeError();
        else if (!SyncNative.GetFileInformationByHandle(h, out var info)) error = Marshal.GetLastPInvokeError();
        else if (!SyncNative.TryReparseTag(h, out uint tag)) error = SyncNative.ERROR_REQUEST_ABORTED;
        // nur echte Links ablehnen: OneDrive-Platzhalter und deduplizierte Dateien tragen auch ein Reparse-Attribut
        else if (SyncScanner.IsLinkLike(tag) || info.NumberOfLinks > 1) error = SyncNative.ERROR_REQUEST_ABORTED;
        else return h;
        h.Dispose();
        return new SafeFileHandle();
    }

    /// <summary>
    /// Fertige Zwischendatei an den Platz bringen, über ihren Griff statt den Namen: wer im Zielordner schreiben darf, könnte sonst
    /// zwischen Prüfen und Umbenennen die Zwischendatei gegen einen Link tauschen, und der landete mit vollen Rechten im Ziel.
    /// Den Ordner hält der Aufrufer fest. Liefert 0 oder einen Win32-Fehlercode (ERROR_ALREADY_EXISTS ohne replace).
    /// </summary>
    // shortcut: wer die Zwischendatei selbst beschreiben darf, kann ihren Inhalt noch ändern, Rechte der Zwischendatei sperren, falls nötig
    public static int PlaceTemp(string tmpLong, string toLong, bool replace)
    {
        using var h = OpenOwnTemp(tmpLong, 0x10000 /* DELETE */, SyncNative.FILE_SHARE_ALL, out int err);
        return h.IsInvalid ? err : Rename(h, toLong, replace);
    }

    /// <summary>
    /// Wie <see cref="PlaceTemp(string, string, bool)"/>, über den noch offenen Griff der Kopie (<see cref="Context.Held"/>): kein
    /// erneutes Öffnen (das wartet, bis der Virenscanner die gerade geschlossene Datei geprüft hat) und kein Moment, in dem die
    /// Zwischendatei getauscht werden könnte. ERROR_ACCESS_DENIED: der Griff darf nicht umbenennen, dann über den Namen.
    /// </summary>
    public static int PlaceTemp(SafeFileHandle own, string toLong, bool replace)
    {
        if (!SyncNative.GetFileInformationByHandle(own, out var info)) return Marshal.GetLastPInvokeError();
        // ein fester Link auf die Kopie bliebe nach dem Umbenennen bestehen und zeigte auf Daten, die Gimbo mit vollen Rechten las
        return info.NumberOfLinks > 1 ? SyncNative.ERROR_REQUEST_ABORTED : Rename(own, toLong, replace);
    }

    private static int Rename(SafeFileHandle h, string toLong, bool replace)
    {
        int nameBytes = toLong.Length * sizeof(char);
        var buf = new byte[sizeof(SyncNative.FileRenameInfo) + nameBytes];
        fixed (byte* b = buf)
        fixed (char* name = toLong)
        {
            var info = (SyncNative.FileRenameInfo*)b;
            info->FileNameLength = (uint)nameBytes;
            Buffer.MemoryCopy(name, &info->FileName, nameBytes, nameBytes);
            if (replace)
            {
                // POSIX: ersetzt auch ein Ziel, das gerade (mit Löschfreigabe) offen ist; nicht jedes Dateisystem kann das
                info->Flags = 0x1 /* REPLACE_IF_EXISTS */ | 0x2 /* POSIX_SEMANTICS */;
                if (SyncNative.SetFileInformationByHandle(h, SyncNative.FileRenameInfoExClass, b, (uint)buf.Length)) return 0;
                info->Flags = 1; // ReplaceIfExists
            }
            return SyncNative.SetFileInformationByHandle(h, SyncNative.FileRenameInfoClass, b, (uint)buf.Length) ? 0 : Marshal.GetLastPInvokeError();
        }
    }

    /// <summary>Zeiten und Attribute der Zwischendatei in einem Aufruf setzen (geht auch bei schreibgeschützten Dateien).</summary>
    public static int SetTimesAndAttributes(string longPath, long createTicks, long writeTicks, FileAttributes attributes)
    {
        using var h = OpenOwnTemp(longPath, SyncNative.FILE_WRITE_ATTRIBUTES, SyncNative.FILE_SHARE_ALL, out int openErr);
        return h.IsInvalid ? openErr : SetTimesAndAttributes(h, createTicks, writeTicks, attributes);
    }

    /// <summary>Wie oben, über den noch offenen Griff der Kopie.</summary>
    public static int SetTimesAndAttributes(SafeFileHandle h, long createTicks, long writeTicks, FileAttributes attributes)
    {
        const FileAttributes keep = FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System | FileAttributes.Archive | FileAttributes.NotContentIndexed;
        uint attr = (uint)(attributes & keep);
        var info = new SyncNative.FileBasicInfo
        {
            CreationTime = createTicks > SyncNative.FileTimeOffset ? SyncNative.FileTimeFromTicks(createTicks) : 0,
            LastWriteTime = writeTicks > SyncNative.FileTimeOffset ? SyncNative.FileTimeFromTicks(writeTicks) : 0,
            FileAttributes = attr == 0 ? (uint)FileAttributes.Normal : attr,
        };
        return SyncNative.SetFileInformationByHandle(h, SyncNative.FileBasicInfoClass, &info, (uint)sizeof(SyncNative.FileBasicInfo)) ? 0 : Marshal.GetLastPInvokeError();
    }

    /// <summary>NTFS-Berechtigungen (DACL) übernehmen; geerbte Einträge kommen vom Zielordner.
    /// sourceAt: wo die Quelle liegen muss (wie bei <see cref="Context.SourceAt"/>; null = ungeprüft).</summary>
    public static int CopyPermissions(string sourceLong, string destLong, string? sourceAt)
    {
        const int SE_FILE_OBJECT = 1;
        const uint READ_CONTROL = 0x20000;
        const uint DACL_SECURITY_INFORMATION = 0x4;
        const uint PROTECTED_DACL_SECURITY_INFORMATION = 0x80000000;
        const uint UNPROTECTED_DACL_SECURITY_INFORMATION = 0x20000000;
        const ushort SE_DACL_PROTECTED = 0x1000;
        nint dacl = 0, sd = 0;
        // am geprüften Griff lesen: über den Pfad brächte ein eben getauschter Link die Rechte einer fremden Datei
        using (var src = SyncNative.CreateFile(sourceLong, READ_CONTROL, SyncNative.FILE_SHARE_ALL, 0, SyncNative.OPEN_EXISTING, SyncNative.FILE_FLAG_BACKUP_SEMANTICS, 0))
        {
            if (src.IsInvalid) return Marshal.GetLastPInvokeError();
            if (sourceAt != null && !Util.RedirectionGuard.IsAt(src, sourceAt)) return SyncNative.ERROR_REQUEST_ABORTED;
            int err = SyncNative.GetSecurityInfo(src, SE_FILE_OBJECT, DACL_SECURITY_INFORMATION, null, null, &dacl, null, &sd);
            if (err != 0) return err;
        }
        try
        {
            uint info = DACL_SECURITY_INFORMATION;
            if (SyncNative.GetSecurityDescriptorControl(sd, out ushort control, out _))
                info |= (control & SE_DACL_PROTECTED) != 0 ? PROTECTED_DACL_SECURITY_INFORMATION : UNPROTECTED_DACL_SECURITY_INFORMATION;
            // über den Namen, weil nur so die geerbten Einträge des Zielordners dazukommen; der Griff mit Lesezugriff ohne
            // Löschfreigabe hält ihn so lange fest, dass der Name genau diese Datei meint
            using var dest = OpenOwnTemp(destLong, 1 /* FILE_READ_DATA */, 3 /* READ | WRITE */, out int openErr);
            if (dest.IsInvalid) return openErr;
            return SyncNative.SetNamedSecurityInfo(destLong, SE_FILE_OBJECT, info, 0, 0, dacl, 0);
        }
        finally
        {
            if (sd != 0) SyncNative.LocalFree(sd);
        }
    }
}

/// <summary>Inhaltsvergleich zweier Dateien: große Blöcke, beide Dateien gleichzeitig lesen.</summary>
public static class ContentComparer
{
    private const int BlockSize = 1024 * 1024;

    /// <summary>true = gleicher Inhalt. Lesefehler gelten als „verschieden“ (für Prüfungen nach dem Kopieren und vor dem
    /// Verschieben: dann wird nichts als gleich angenommen).</summary>
    public static bool SameContent(string pathA, string pathB, CancellationToken ct = default, PauseGate? pause = null, string? atA = null, string? atB = null) =>
        CompareContent(pathA, pathB, ct, pause, atA, atB) == true;

    /// <summary>true = gleicher Inhalt, false = verschieden, null = nicht lesbar (unbekannt) oder liegt nicht bei atA/atB
    /// (\\?\-Pfad ohne Verknüpfungen, null = ungeprüft).</summary>
    public static bool? CompareContent(string pathA, string pathB, CancellationToken ct = default, PauseGate? pause = null, string? atA = null, string? atB = null)
    {
        byte[] a = ArrayPool<byte>.Shared.Rent(BlockSize), b = ArrayPool<byte>.Shared.Rent(BlockSize);
        try
        {
            using SafeFileHandle ha = Open(pathA, atA), hb = Open(pathB, atB);
            long len = RandomAccess.GetLength(ha);
            if (len != RandomAccess.GetLength(hb)) return false;
            long pos = 0;
            while (pos < len)
            {
                ct.ThrowIfCancellationRequested();
                pause?.Wait(ct);
                int want = (int)Math.Min(BlockSize, len - pos);
                var tb = Task.Run(() => ReadFully(hb, b.AsMemory(0, want), pos));
                int ra;
                try
                {
                    ra = ReadFully(ha, a.AsMemory(0, want), pos);
                }
                catch
                {
                    // B liest womöglich noch in Puffer b: erst abwarten, bevor er in den Pool zurückgeht. Sonst bekäme ihn der
                    // nächste Vergleich (FindDifferences läuft parallel), B schriebe hinein und der sähe „verschieden“
                    try { tb.Wait(); } catch (AggregateException) { }
                    throw;
                }
                int rb = tb.GetAwaiter().GetResult();
                if (ra != want || rb != want) return false;
                if (!a.AsSpan(0, want).SequenceEqual(b.AsSpan(0, want))) return false;
                pos += want;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(a);
            ArrayPool<byte>.Shared.Return(b);
        }
    }

    /// <summary>
    /// Schnelle Stichprobe vor dem Verschieben: kleine Dateien ganz, große Anfang und Ende (je 64 KB). Fängt Fehlzuordnungen
    /// ab, ohne den Vorteil des Verschiebens (nichts kopieren) aufzugeben.
    /// </summary>
    public static bool LikelySameContent(string pathA, string pathB, CancellationToken ct = default, string? atA = null, string? atB = null)
    {
        const int Part = 64 * 1024;
        byte[] a = ArrayPool<byte>.Shared.Rent(Part), b = ArrayPool<byte>.Shared.Rent(Part);
        try
        {
            using SafeFileHandle ha = Open(pathA, atA), hb = Open(pathB, atB);
            long len = RandomAccess.GetLength(ha);
            if (len != RandomAccess.GetLength(hb)) return false;
            if (len <= 2 * Part)
            {
                ha.Dispose();
                hb.Dispose();
                return SameContent(pathA, pathB, ct, null, atA, atB);
            }
            foreach (long offset in new[] { 0, len - Part })
            {
                ct.ThrowIfCancellationRequested();
                if (ReadFully(ha, a.AsMemory(0, Part), offset) != Part || ReadFully(hb, b.AsMemory(0, Part), offset) != Part) return false;
                if (!a.AsSpan(0, Part).SequenceEqual(b.AsSpan(0, Part))) return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(a);
            ArrayPool<byte>.Shared.Return(b);
        }
    }

    private static SafeFileHandle Open(string path, string? at)
    {
        var h = File.OpenHandle(SyncPaths.Long(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan);
        if (at == null || Util.RedirectionGuard.IsAt(h, at)) return h;
        h.Dispose();
        throw new IOException(Util.L.T("Pfad führt über eine Verknüpfung", "path leads through a link"));
    }

    private static int ReadFully(SafeFileHandle h, Memory<byte> buffer, long offset)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int n = RandomAccess.Read(h, buffer.Span[total..], offset + total);
            if (n <= 0) break;
            total += n;
        }
        return total;
    }

    /// <summary>
    /// Alle Kandidaten vergleichen (parallel begrenzt) und die verschiedenen als Schlüssel für
    /// <see cref="SyncPlanInput.ContentDiffers"/> liefern. Nicht lesbare Paare kommen nach <paramref name="unreadable"/>
    /// (für <see cref="SyncPlanInput.ContentUnknown"/>), nicht zu den verschiedenen.
    /// </summary>
    public static HashSet<long> FindDifferences(ScanTree left, ScanTree right, IReadOnlyList<(int Left, int Right)> pairs, int parallelism,
        IProgress<RunProgress>? progress = null, PauseGate? pause = null, CancellationToken ct = default, HashSet<long>? unreadable = null)
    {
        var differs = new HashSet<long>();
        if (pairs.Count == 0) return differs;
        long total = 0;
        foreach (var p in pairs) total += left[p.Left].Size;
        long done = 0, items = 0;
        var clock = Stopwatch.StartNew();
        long lastReport = 0;
        Parallel.ForEach(pairs, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parallelism), CancellationToken = ct }, p =>
        {
            string a = left.FullPath(p.Left), b = right.FullPath(p.Right);
            bool? same = CompareContent(a, b, ct, pause, At(left, p.Left), At(right, p.Right));
            if (same == false)
                lock (differs) differs.Add(SyncPlanner.ContentKey(p.Left, p.Right));
            else if (same == null)
            {
                var set = unreadable ?? differs; // ohne eigene Liste wie bisher als „verschieden“
                lock (set) set.Add(SyncPlanner.ContentKey(p.Left, p.Right));
            }
            long d = Interlocked.Add(ref done, left[p.Left].Size);
            long n = Interlocked.Increment(ref items);
            long now = clock.ElapsedMilliseconds;
            long last = Interlocked.Read(ref lastReport);
            if (progress != null && now - last >= 200 && Interlocked.CompareExchange(ref lastReport, now, last) == last)
                progress.Report(new RunProgress(RunPhase.Compare, d, total, n, pairs.Count, a, now > 0 ? d * 1000.0 / now : 0));
        });
        return differs;

        static string? At(ScanTree t, int i) => t.FinalRoot is { } f ? SyncPaths.Combine(f.TrimEnd('\\'), t.RelativePath(i)) : null;
    }
}
