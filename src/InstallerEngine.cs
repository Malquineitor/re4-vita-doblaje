using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Re4VitaDub;

public sealed class InstallResult
{
    public string BackupFolder { get; init; } = string.Empty;
    public bool AlreadyInstalled { get; init; }
}

public static class InstallerEngine
{
    private const string Title = "RE4GC0001";
    private const string PortVersion = "1.0.2";
    private const long NativePakSize = 3040116736;
    private const string NativeHeader = "0aaaec6fcc89613528086ddf9d9a9c667f676a1bab53962fb9a19bcd9aedb250";
    private const string NativeExecutable = "9d5fd10143437da8f6c397f7b23a6d2fcd11a8066ab7e57adc6b4a8e41b98d3d";
    private const string NativeChecksums = "4df32096ae220100a1796003b8db6b5d8ade3c5ea6935ead05bd618b1a0fee87";
    private const string ReleaseManifest = "2cce95161efa8a975e126a6e4b2ecc10d0204fb122375eac28a7c9e66e24ebc0";
    private const int PatchBytes = 4558848;
    private const int ManifestMaxBytes = 128 * 1024;
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private static readonly string[] OverlayPaths =
    [
        "Movie/adaend_c.mp4", "Movie/adaend_m.mp4", "Movie/ending.mp4", "Movie/opening.mp4",
        "Movie/r229_ev.mp4", "ss/Cmn/title.snd", "ss/Eng/title.snd", "bgm/bio4evt.sbb", "bgm/bio4str.hed"
    ];

    public static string? ResolveGame(string selection)
    {
        if (string.IsNullOrWhiteSpace(selection))
            return null;

        try
        {
            string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(selection));
            foreach (string path in new[] { folder, Path.Combine(folder, Title), Path.Combine(folder, "app", Title) })
            {
                if (!Path.GetFileName(path).Equals(Title, StringComparison.OrdinalIgnoreCase))
                    continue;

                string sfo = Path.Combine(path, "sce_sys", "param.sfo");
                if (File.Exists(sfo) && File.Exists(Path.Combine(path, "eboot.bin")) &&
                    File.Exists(Path.Combine(path, "data", "re4gc", "data.pak")) && ReadTitle(sfo) == Title)
                    return path;
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
        return null;
    }

    public static InstallResult Install(string selection, string packagePath, string backupRoot, Action<string> progress)
    {
        string game = RequireGame(selection);
        using var zip = ZipFile.OpenRead(packagePath);
        progress("Verificando el paquete de voces…");
        byte[] plan = ReadEntry(Entry(zip, "manifest.json"), ManifestMaxBytes);
        Manifest manifest = ReadManifest(plan);
        ValidateEntries(zip, manifest);
        byte[] dubbed = ReadEntry(Entry(zip, "native-dubbed.bin"), PatchBytes);
        byte[] dubbedSum = ReadEntry(Entry(zip, "dubbed.sum"), 65536);
        CheckHash(dubbed, manifest.PatchBytesSha256, "los cambios de diálogo");
        CheckHash(dubbedSum, manifest.SumAfterSha256, "las sumas del doblaje");

        progress("Comprobando la versión del juego y sus archivos…");
        using FileStream pak = OpenGame(game, manifest);
        string sumPath = GamePath(game, "data/re4gc/data.pak.sum");
        byte[] beforeSum = ReadFile(sumPath, 65536);
        bool stock = Match(Sha(beforeSum), NativeChecksums);
        Require(stock || Match(Sha(beforeSum), manifest.SumAfterSha256),
            "El índice de archivos no coincide con el del port 1.0.2 compatible.");
        ValidateSum(manifest, beforeSum, dubbedSum, stock);
        var original = new byte[PatchBytes];
        foreach (Asset asset in manifest.Assets)
        {
            byte[] contents = ReadAsset(pak, asset);
            CheckAsset(contents, asset, stock);
            if (stock)
            {
                var (soundStart, soundEnd) = FindSound(contents, asset.File);
                foreach (int[] chunk in asset.Chunks)
                {
                    int start = chunk[0];
                    int size = chunk[1] - start;
                    contents.AsSpan(start, size).CopyTo(original.AsSpan(chunk[2], size));
                    var replacement = dubbed.AsSpan(chunk[2], size);
                    for (int i = 0; i < size; i++)
                    {
                        int position = start + i;
                        if ((position < soundStart || position >= soundEnd) && contents[position] != replacement[i])
                            throw new InvalidDataException("El paquete de voces contiene cambios fuera del bloque de sonido de " + asset.File + ".");
                    }
                    replacement.CopyTo(contents.AsSpan(start, size));
                }
                CheckAsset(contents, asset, false);
            }
        }

        if (!stock)
        {
            VerifyOverlays(game, manifest);
            return new InstallResult { AlreadyInstalled = true };
        }

        progress("Guardando los originales en el equipo…");
        string backup = SaveBackup(game, backupRoot, plan, manifest, beforeSum, original, dubbed);
        var snapshot = new Snapshot(backup, manifest, beforeSum, original, dubbed, ReadBackupInfo(backup, manifest));
        try
        {
            foreach (Overlay overlay in manifest.Overlays)
            {
                progress("Instalando " + overlay.File + "…");
                using Stream source = Entry(zip, "overlay/" + overlay.File).Open();
                ReplaceVerified(OverlayPath(game, overlay.File), source, overlay.Size, overlay.Sha256);
            }
            progress("Aplicando las voces de salas y personajes…");
            WriteNative(pak, manifest.Assets, dubbed);
            ReplaceBytes(sumPath, dubbedSum);
            VerifyNative(pak, manifest, false);
            CheckHash(ReadFile(sumPath, 65536), manifest.SumAfterSha256, "el índice instalado");
            VerifyOverlays(game, manifest);
        }
        catch (Exception installError)
        {
            try
            {
                progress("Se interrumpió la instalación. Restaurando los archivos originales…");
                List<Asset> modified = ValidateRestore(game, pak, snapshot);
                RestoreFiles(game, pak, snapshot, modified);
            }
            catch (Exception restoreError)
            {
                throw new IOException("La instalación se interrumpió. Vuelve a conectar la Vita y restaura con esta copia: " +
                    backup + "\r\n" + restoreError.Message, installError);
            }
            throw new IOException("La instalación se interrumpió y se recuperaron los archivos originales. " +
                installError.Message, installError);
        }
        return new InstallResult { BackupFolder = backup };
    }

    public static void Restore(string selection, string backupFolder, Action<string> progress)
    {
        string game = RequireGame(selection);
        string backup = Path.GetFullPath(backupFolder);
        EnsureOutsideGame(game, backup);
        progress("Comprobando el respaldo y los archivos de la Vita…");
        Manifest manifest = ReadManifest(ReadFile(Path.Combine(backup, "manifest.json"), ManifestMaxBytes));
        BackupInfo info = ReadBackupInfo(backup, manifest);
        byte[] sum = ReadFile(Path.Combine(backup, "original.sum"), 65536);
        byte[] originals = ReadFile(Path.Combine(backup, "native-original.bin"), PatchBytes);
        byte[] dubbed = ReadFile(Path.Combine(backup, "native-dubbed.bin"), PatchBytes);
        Require(originals.Length == PatchBytes && dubbed.Length == PatchBytes, "El respaldo de las voces está incompleto.");
        CheckHash(sum, NativeChecksums, "el índice original del respaldo");
        CheckHash(dubbed, manifest.PatchBytesSha256, "el registro de cambios del respaldo");
        var snapshot = new Snapshot(backup, manifest, sum, originals, dubbed, info);
        using FileStream pak = OpenGame(game, manifest);
        List<Asset> modified = ValidateRestore(game, pak, snapshot);
        progress("Restaurando los archivos originales…");
        RestoreFiles(game, pak, snapshot, modified);
    }

    private static string RequireGame(string selection)
    {
        string game = ResolveGame(selection) ?? throw new InvalidOperationException("No se encontró RE4GC0001. Elige la unidad de VitaShell o la carpeta del port.");
        DirectoryInfo? parent = Directory.GetParent(game);
        if (parent?.Name.Equals("app", StringComparison.OrdinalIgnoreCase) == true && parent.Parent is not null)
            Require(!Directory.Exists(Path.Combine(parent.Parent.FullName, "data", "re4gc", "langs")),
                "Esta instalación usa idiomas externos en data/re4gc/langs. Selecciona una instalación compatible para evitar mezclar sus archivos.");
        return game;
    }

    private static string ReadTitle(string sfo)
    {
        byte[] bytes = ReadFile(sfo, 65536);
        if (bytes.Length < 20 || UInt(bytes, 0) != 0x46535000)
            return string.Empty;

        long keyBase = UInt(bytes, 8), valueBase = UInt(bytes, 12), count = UInt(bytes, 16);
        if (20 + 16 * count > keyBase || keyBase > valueBase || valueBase > bytes.Length)
            return string.Empty;

        for (int index = 0; index < count; index++)
        {
            int offset = 20 + index * 16;
            long key = keyBase + BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset));
            long value = valueBase + UInt(bytes, offset + 12);
            int keyEnd = key < valueBase ? Array.IndexOf(bytes, (byte)0, (int)key, (int)(valueBase - key)) : -1;
            if (keyEnd < 0 || !bytes.AsSpan((int)key, keyEnd - (int)key).SequenceEqual("TITLE_ID"u8))
                continue;
            long length = UInt(bytes, offset + 4);
            return length == Title.Length + 1 && value + length <= bytes.Length
                ? Encoding.ASCII.GetString(bytes, (int)value, (int)length - 1) : string.Empty;
        }
        return string.Empty;
    }

    private static Manifest ReadManifest(byte[] bytes)
    {
        CheckHash(bytes, ReleaseManifest, "el manifiesto de esta versión del instalador");
        Manifest m = JsonSerializer.Deserialize<Manifest>(bytes, Json) ?? throw new InvalidDataException("Falta el manifiesto del doblaje.");
        Require(m.Format == 1 && m.PortVersion == PortVersion && m.TitleId == Title && m.PakSize == NativePakSize &&
            Match(m.HeaderSha256, NativeHeader) && Match(m.EbootSha256, NativeExecutable) && Match(m.SumBeforeSha256, NativeChecksums) &&
            IsHash(m.SumAfterSha256) && IsHash(m.PatchBytesSha256), "El manifiesto no corresponde a este port 1.0.2.");
        Require(m.Assets.Length == 63 && m.Assets.Select(a => a.Index).Distinct().Count() == 63 &&
            m.Assets.Select(a => a.File).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 63,
            "No están los 63 bloques de sonido esperados.");

        int blobPosition = 0;
        foreach (Asset a in m.Assets)
        {
            Require(IsAssetName(a.File) && a.Size >= 1024 && a.Size <= 32 * 1024 * 1024 && a.Index >= 0 && a.Index < 8192 &&
                a.Offset >= 65536 && a.Offset <= m.PakSize - a.Size && IsHash(a.ShaBefore) && IsHash(a.ShaAfter) && a.Chunks.Length > 0,
                "Hay un bloque de sonido con parámetros inesperados.");
            int previousEnd = 0;
            foreach (int[] chunk in a.Chunks)
            {
                Require(chunk.Length == 3 && chunk[0] >= previousEnd && chunk[1] > chunk[0] && chunk[1] <= a.Size &&
                    chunk[2] == blobPosition && chunk[1] - chunk[0] <= PatchBytes - blobPosition,
                    "Hay un intervalo de audio fuera de sus límites.");
                previousEnd = chunk[1];
                blobPosition += chunk[1] - chunk[0];
            }
        }
        Require(blobPosition == PatchBytes, "Los cambios de audio están incompletos.");
        Require(m.Overlays.Length == OverlayPaths.Length &&
            m.Overlays.Select(o => o.File).ToHashSet(StringComparer.Ordinal).SetEquals(OverlayPaths) &&
            m.Overlays.All(o => o.Size > 0 && o.Size <= 200000000 && IsHash(o.Sha256)) && m.Overlays.Sum(o => o.Size) <= 305000000,
            "El paquete de videos y voces tiene archivos inesperados.");
        return m;
    }

    private static bool IsAssetName(string name)
    {
        string[] parts = name.Split('/');
        return parts.Length == 2 && parts[0].Length > 0 && parts[0].All(char.IsAsciiLetterOrDigit) &&
            Path.GetFileNameWithoutExtension(parts[1]).Length > 0 && Path.GetFileNameWithoutExtension(parts[1]).All(char.IsAsciiLetterOrDigit) &&
            (parts[1].EndsWith(".das", StringComparison.OrdinalIgnoreCase) || parts[1].EndsWith(".drs", StringComparison.OrdinalIgnoreCase));
    }

    private static void ValidateEntries(ZipArchive zip, Manifest m)
    {
        string[] fixedEntries = ["manifest.json", "native-dubbed.bin", "dubbed.sum"];
        var expected = fixedEntries.Concat(m.Overlays.Select(o => "overlay/" + o.File)).ToHashSet(StringComparer.Ordinal);
        Require(zip.Entries.Count == expected.Count && expected.SetEquals(zip.Entries.Select(e => e.FullName)),
            "El ZIP contiene archivos inesperados o está incompleto.");
        Require(Entry(zip, "native-dubbed.bin").Length == PatchBytes, "El ZIP contiene cambios de audio incompletos.");
        foreach (Overlay o in m.Overlays)
        {
            ZipArchiveEntry entry = Entry(zip, "overlay/" + o.File);
            Require(entry.Length == o.Size, "El tamaño de " + o.File + " es incorrecto.");
            using Stream source = entry.Open();
            Require(Match(Sha(source), o.Sha256), "El ZIP contiene un archivo alterado: " + o.File + ".");
        }
    }

    private static FileStream OpenGame(string game, Manifest m)
    {
        string executable = GamePath(game, "eboot.bin");
        Require(Match(ShaFile(executable), NativeExecutable), "La aplicación no coincide con el port de Catchuru 1.0.2 probado.");
        foreach (Asset a in m.Assets)
            Require(!File.Exists(OverlayPath(game, a.File)), "Hay un archivo suelto de una instalación anterior: " + a.File + ".");

        var pak = new FileStream(GamePath(game, "data/re4gc/data.pak"), FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        try
        {
            Require(pak.Length == NativePakSize, "El tamaño de data.pak no corresponde a la versión compatible.");
            byte[] first = new byte[16];
            pak.ReadExactly(first);
            uint count = UInt(first, 8), namesSize = UInt(first, 12);
            Require(first.AsSpan(0, 4).SequenceEqual("RE4P"u8) && UInt(first, 4) == 2 &&
                count > 0 && count < 8192 && namesSize <= 128 * 1024, "La cabecera de data.pak no coincide.");
            byte[] header = new byte[16 + 24 * count + namesSize];
            first.CopyTo(header, 0);
            pak.ReadExactly(header.AsSpan(16));
            CheckHash(header, NativeHeader, "la cabecera del port");
            int nameBase = 16 + 24 * (int)count;
            foreach (Asset a in m.Assets)
            {
                Require(a.Index < count, "Una entrada de audio no existe en la tabla del juego.");
                int record = 16 + 24 * a.Index;
                uint nameOffset = UInt(header, record + 12);
                Require(nameOffset < namesSize, "Una entrada de audio tiene un nombre fuera de la tabla.");
                int name = nameBase + (int)nameOffset;
                int end = Array.IndexOf(header, (byte)0, name);
                Require(end >= name && Encoding.UTF8.GetString(header, name, end - name).Equals(a.File, StringComparison.OrdinalIgnoreCase) &&
                    UInt(header, record + 4) == 0 && UInt(header, record + 8) == a.Size &&
                    BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(record + 16)) == a.Offset,
                    "El bloque de audio no coincide con la tabla del port: " + a.File + ".");
            }
            return pak;
        }
        catch
        {
            pak.Dispose();
            throw;
        }
    }

    private static void ValidateSum(Manifest manifest, byte[] current, byte[] dubbed, bool stock)
    {
        Require(current.Length == dubbed.Length && current.Length >= 16 && current.AsSpan(0, 4).SequenceEqual("RE4S"u8),
            "El formato del índice de archivos es incorrecto.");
        byte[] old = (byte[])current.Clone();
        byte[] expected = (byte[])current.Clone();
        foreach (Asset a in manifest.Assets)
        {
            int pos = 16 + 4 * a.Index;
            Require(pos + 4 <= current.Length, "El índice de audio está fuera de límites.");
            BinaryPrimitives.WriteUInt32LittleEndian(old.AsSpan(pos), a.CheckBefore);
            BinaryPrimitives.WriteUInt32LittleEndian(expected.AsSpan(pos), a.CheckAfter);
        }
        CheckHash(old, NativeChecksums, "el índice de origen");
        Require(expected.AsSpan().SequenceEqual(dubbed) && (stock ? old : expected).AsSpan().SequenceEqual(current),
            "El índice del doblaje modifica entradas ajenas al sonido.");
    }

    private static (int Start, int End) FindSound(byte[] bytes, string file)
    {
        for (int pos = 0x20; pos < 0x400; pos += 0x20)
        {
            uint type = UInt(bytes, pos);
            if (type == uint.MaxValue)
                break;
            long size = UInt(bytes, pos + 4), start = UInt(bytes, pos + 12);
            if (type == 4 && size > 0 && start >= 0x400 && start + size <= bytes.Length)
                return ((int)start, (int)(start + size));
        }
        throw new InvalidDataException("No se encontró el banco de sonido de " + file + ".");
    }

    private static string SaveBackup(string game, string root, byte[] plan, Manifest m, byte[] sum, byte[] original, byte[] dubbed)
    {
        string folder = Path.Combine(Path.GetFullPath(root), Title + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]);
        EnsureOutsideGame(game, folder);
        Directory.CreateDirectory(folder);
        WriteBytes(Path.Combine(folder, "manifest.json"), plan);
        WriteBytes(Path.Combine(folder, "original.sum"), sum);
        WriteBytes(Path.Combine(folder, "native-original.bin"), original);
        WriteBytes(Path.Combine(folder, "native-dubbed.bin"), dubbed);
        var info = new BackupInfo { Format = 1, Overlays = new OverlayBackup[m.Overlays.Length] };
        for (int i = 0; i < m.Overlays.Length; i++)
        {
            string file = m.Overlays[i].File;
            string path = OverlayPath(game, file);
            var item = new OverlayBackup { File = file };
            if (File.Exists(path))
            {
                using FileStream input = File.OpenRead(path);
                item.Size = input.Length;
                item.Sha256 = Sha(input);
                input.Position = 0;
                ReplaceVerified(LocalOriginal(folder, i), input, item.Size, item.Sha256);
            }
            info.Overlays[i] = item;
        }
        WriteBytes(Path.Combine(folder, "backup.json"), JsonSerializer.SerializeToUtf8Bytes(info, Json));
        return folder;
    }

    private static BackupInfo ReadBackupInfo(string backup, Manifest m)
    {
        BackupInfo info = JsonSerializer.Deserialize<BackupInfo>(ReadFile(Path.Combine(backup, "backup.json"), 65536), Json)
            ?? throw new InvalidDataException("El respaldo está incompleto.");
        Require(info.Format == 1 && info.Overlays.Length == m.Overlays.Length, "El respaldo tiene un formato inesperado.");
        for (int i = 0; i < info.Overlays.Length; i++)
        {
            OverlayBackup item = info.Overlays[i];
            Require(item.File == m.Overlays[i].File && (item.Sha256 == null ? item.Size == 0 : item.Size >= 0 && IsHash(item.Sha256)),
                "Hay archivos inesperados en el respaldo.");
        }
        return info;
    }

    private static List<Asset> ValidateRestore(string game, FileStream pak, Snapshot snapshot)
    {
        Manifest m = snapshot.Manifest;
        string sum = GamePath(game, "data/re4gc/data.pak.sum");
        if (File.Exists(sum))
        {
            string hash = Sha(ReadFile(sum, 65536));
            Require(Match(hash, m.SumAfterSha256) || Match(hash, NativeChecksums), "El índice tiene cambios fuera de esta instalación.");
        }
        var modified = new List<Asset>();
        foreach (Asset a in m.Assets)
        {
            byte[] current = ReadAsset(pak, a);
            bool needsRestore = false;
            foreach (int[] chunk in a.Chunks)
            {
                int start = chunk[0], size = chunk[1] - start, backupOffset = chunk[2];
                for (int i = 0; i < size; i++)
                {
                    byte original = snapshot.Original[backupOffset + i];
                    int pos = start + i;
                    if (current[pos] != original)
                    {
                        if (current[pos] != snapshot.Dubbed[backupOffset + i])
                            throw new InvalidDataException("Hay cambios ajenos al doblaje en " + a.File + ".");
                        current[pos] = original;
                        needsRestore = true;
                    }
                }
            }
            CheckAsset(current, a, true);
            if (needsRestore)
                modified.Add(a);
        }
        for (int i = 0; i < m.Overlays.Length; i++)
        {
            Overlay o = m.Overlays[i];
            OverlayBackup original = snapshot.Info.Overlays[i];
            if (original.Sha256 != null)
                Require(FileHashMatches(LocalOriginal(snapshot.Folder, i), original.Size, original.Sha256),
                    "El respaldo de " + o.File + " está incompleto o cambió.");
            string file = OverlayPath(game, o.File);
            if (File.Exists(file))
            {
                string hash = ShaFile(file);
                Require(Match(hash, original.Sha256) || Match(hash, o.Sha256), "El archivo " + o.File + " cambió después de la instalación.");
            }
        }
        return modified;
    }

    private static void RestoreFiles(string game, FileStream pak, Snapshot snapshot, List<Asset> modified)
    {
        Manifest m = snapshot.Manifest;
        if (modified.Count > 0)
            WriteNative(pak, modified, snapshot.Original);
        string sum = GamePath(game, "data/re4gc/data.pak.sum");
        if (!FileHashMatches(sum, snapshot.Sum.Length, NativeChecksums))
            ReplaceBytes(sum, snapshot.Sum);
        CheckHash(ReadFile(sum, 65536), NativeChecksums, "el índice restaurado");
        for (int i = 0; i < m.Overlays.Length; i++)
        {
            OverlayBackup original = snapshot.Info.Overlays[i];
            string path = OverlayPath(game, original.File);
            if (original.Sha256 == null)
            {
                if (File.Exists(path))
                    File.Delete(path);
                Require(!File.Exists(path), "No se pudo retirar " + original.File + ".");
            }
            else if (!FileHashMatches(path, original.Size, original.Sha256))
            {
                using FileStream source = File.OpenRead(LocalOriginal(snapshot.Folder, i));
                ReplaceVerified(path, source, original.Size, original.Sha256);
                Require(FileHashMatches(path, original.Size, original.Sha256), "No se pudo restaurar " + original.File + ".");
            }
        }
        VerifyNative(pak, m, true);
    }

    private static void WriteNative(FileStream pak, IEnumerable<Asset> assets, byte[] blob)
    {
        foreach (Asset a in assets)
        {
            foreach (int[] chunk in a.Chunks)
            {
                pak.Position = a.Offset + chunk[0];
                pak.Write(blob.AsSpan(chunk[2], chunk[1] - chunk[0]));
            }
        }
        pak.Flush(true);
    }

    private static byte[] ReadAsset(FileStream pak, Asset a)
    {
        var result = new byte[a.Size];
        pak.Position = a.Offset;
        pak.ReadExactly(result);
        return result;
    }

    private static void VerifyNative(FileStream pak, Manifest m, bool stock)
    {
        foreach (Asset a in m.Assets)
            CheckAsset(ReadAsset(pak, a), a, stock);
    }

    private static void CheckAsset(byte[] bytes, Asset a, bool stock)
    {
        string expected = stock ? a.ShaBefore : a.ShaAfter;
        uint check = stock ? a.CheckBefore : a.CheckAfter;
        Require(Match(Sha(bytes), expected) && ContentChecksum(bytes) == check, "El bloque " + a.File + " no coincide con el contenido esperado.");
    }

    private static uint ContentChecksum(byte[] bytes)
    {
        uint hash = 0x811c9dc5u ^ (uint)bytes.Length;
        int bound = bytes.Length & ~3;
        for (int i = 0; i < bound; i += 4)
            hash = unchecked((hash ^ UInt(bytes, i)) * 0x01000193u);
        for (int i = bound; i < bytes.Length; i++)
            hash = unchecked((hash ^ bytes[i]) * 0x01000193u);
        return hash;
    }

    private static void VerifyOverlays(string game, Manifest m)
    {
        foreach (Overlay o in m.Overlays)
            Require(FileHashMatches(OverlayPath(game, o.File), o.Size, o.Sha256), "El archivo " + o.File + " falta o no coincide con el doblaje.");
    }

    private static bool FileHashMatches(string file, long size, string hash)
        => File.Exists(file) && new FileInfo(file).Length == size && Match(ShaFile(file), hash);

    private static string LocalOriginal(string folder, int index) => Path.Combine(folder, "original-" + index + ".bin");
    private static string OverlayPath(string game, string file) => GamePath(game, "data/re4gc/langs/esp/audio/" + file);

    private static string GamePath(string game, string relative)
    {
        string current = game;
        Require((File.GetAttributes(current) & FileAttributes.ReparsePoint) == 0, "El directorio del juego es un enlace.");
        foreach (string part in relative.Split('/'))
        {
            current = Path.Combine(current, part);
            if (File.Exists(current) || Directory.Exists(current))
                Require((File.GetAttributes(current) & FileAttributes.ReparsePoint) == 0, "El juego contiene un enlace inesperado: " + relative + ".");
        }
        return current;
    }

    private static void EnsureOutsideGame(string game, string backup)
    {
        string relative = Path.GetRelativePath(game, backup);
        Require(Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal),
            "Elige una carpeta de respaldo fuera del directorio del juego.");
    }

    private static void ReplaceBytes(string file, byte[] bytes)
    {
        using var content = new MemoryStream(bytes, writable: false);
        ReplaceVerified(file, content, bytes.Length, Sha(bytes));
    }

    private static void ReplaceVerified(string file, Stream content, long size, string hash)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string staged = file + ".re4-doblaje-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] buffer = new byte[128 * 1024];
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long pending = size;
                while (pending > 0)
                {
                    int read = content.Read(buffer.AsSpan(0, (int)Math.Min(pending, buffer.Length)));
                    Require(read > 0, "El archivo de origen está incompleto: " + Path.GetFileName(file));
                    output.Write(buffer.AsSpan(0, read));
                    sha.AppendData(buffer.AsSpan(0, read));
                    pending -= read;
                }
                Require(content.ReadByte() == -1 && Match(Convert.ToHexString(sha.GetHashAndReset()), hash),
                    "El archivo de origen cambió: " + Path.GetFileName(file));
                output.Flush(true);
            }
            File.Move(staged, file, overwrite: true);
        }
        finally
        {
            if (File.Exists(staged))
                File.Delete(staged);
        }
    }

    private static void WriteBytes(string file, byte[] bytes)
    {
        using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(bytes);
        stream.Flush(true);
    }

    private static byte[] ReadFile(string file, int limit)
    {
        using var stream = File.OpenRead(file);
        return ReadBounded(stream, stream.Length, limit);
    }

    private static ZipArchiveEntry Entry(ZipArchive archive, string name)
        => archive.GetEntry(name) ?? throw new InvalidDataException("Falta " + name + " en el paquete.");

    private static byte[] ReadEntry(ZipArchiveEntry entry, int limit)
    {
        using Stream stream = entry.Open();
        return ReadBounded(stream, entry.Length, limit);
    }

    private static byte[] ReadBounded(Stream stream, long length, int limit)
    {
        Require(length >= 0 && length <= limit, "Tamaño de archivo fuera de los límites esperados.");
        var result = new byte[(int)length];
        stream.ReadExactly(result);
        Require(stream.ReadByte() == -1, "Se encontraron datos adicionales inesperados.");
        return result;
    }

    private static uint UInt(byte[] bytes, int pos) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(pos));
    private static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static string Sha(Stream stream) => Convert.ToHexString(SHA256.HashData(stream));
    private static string ShaFile(string file) { using FileStream s = File.OpenRead(file); return Sha(s); }
    private static bool Match(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static bool IsHash(string? hash) => hash?.Length == 64 && hash.All(Uri.IsHexDigit);
    private static void CheckHash(byte[] bytes, string expected, string file) => Require(Match(Sha(bytes), expected), "No coincide la comprobación de " + file + ".");
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }

    private record Snapshot(string Folder, Manifest Manifest, byte[] Sum, byte[] Original, byte[] Dubbed, BackupInfo Info);

    private sealed class Manifest
    {
        public int Format { get; set; }
        public string PortVersion { get; set; } = string.Empty;
        public string TitleId { get; set; } = string.Empty;
        public long PakSize { get; set; }
        public string HeaderSha256 { get; set; } = string.Empty;
        public string EbootSha256 { get; set; } = string.Empty;
        public string SumBeforeSha256 { get; set; } = string.Empty;
        public string SumAfterSha256 { get; set; } = string.Empty;
        public string PatchBytesSha256 { get; set; } = string.Empty;
        public Asset[] Assets { get; set; } = [];
        public Overlay[] Overlays { get; set; } = [];
    }

    private sealed class Asset
    {
        public string File { get; set; } = string.Empty;
        public int Index { get; set; }
        public int Size { get; set; }
        public long Offset { get; set; }
        public string ShaBefore { get; set; } = string.Empty;
        public string ShaAfter { get; set; } = string.Empty;
        public uint CheckBefore { get; set; }
        public uint CheckAfter { get; set; }
        public int[][] Chunks { get; set; } = [];
    }

    private sealed class Overlay
    {
        public string File { get; set; } = string.Empty;
        public long Size { get; set; }
        public string Sha256 { get; set; } = string.Empty;
    }

    private sealed class BackupInfo
    {
        public int Format { get; set; }
        public OverlayBackup[] Overlays { get; set; } = [];
    }

    private sealed class OverlayBackup
    {
        public string File { get; set; } = string.Empty;
        public long Size { get; set; }
        public string? Sha256 { get; set; }
    }
}
