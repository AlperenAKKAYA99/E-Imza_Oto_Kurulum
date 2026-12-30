using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using EImzaOtoKurulum.Compression;

namespace EImzaOtoKurulum
{
    internal sealed class SolidInnerFileEntry
    {
        public string PackageName;
        public string RelativePath;
        public long StartOffset;
        public long Length;
        public string ExpectedSha256;

        public long EndOffset { get { return StartOffset + Length; } }
    }

    /// <summary>
    /// Standart .NET gömülü kaynaklarından (PE Overlay KULLANMADAN, 0 bayt overlay ile)
    /// Solid XZ/LZMA2 paket deposunu okuyan ve her dosyayı SHA-256 ile doğrulayan depo katmanı.
    /// İsteğe bağlı olarak EXE yanında bulunan harici arşiv dosyasını da destekler.
    /// </summary>
    public static class EmbeddedPackageStore
    {
        public const string PayloadResourceName = "EImzaPayload.xz";
        public const string ManifestResourceName = "EImzaManifest.txt";

        private static readonly object _sync = new object();
        private static bool _initialized;
        private static bool _useManagedResource;
        private static Assembly _resourceAssembly;
        private static string _externalPayloadPath;
        private static long _totalUncompressedBytes;

        private static readonly Dictionary<string, long> _packageSizes =
            new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<SolidInnerFileEntry> _innerFiles =
            new List<SolidInnerFileEntry>();

        private static string _preparedStagingRoot;
        private static HashSet<string> _preparedPackages;

        public static void Initialize(Assembly overrideAssembly = null)
        {
            lock (_sync)
            {
                if (_initialized && overrideAssembly == null)
                    return;

                _packageSizes.Clear();
                _innerFiles.Clear();
                _useManagedResource = false;
                _resourceAssembly = null;
                _externalPayloadPath = null;
                _totalUncompressedBytes = 0;
                _preparedStagingRoot = null;
                _preparedPackages = null;
                _initialized = true;

                Assembly asm = overrideAssembly ?? Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
                if (asm != null)
                {
                    if (TryLoadFromManagedResources(asm))
                        return;
                }

                // Fallback: Check current executing assembly if EntryAssembly was null (e.g., hosted/test runner)
                Assembly execAsm = Assembly.GetExecutingAssembly();
                if (execAsm != null && execAsm != asm)
                {
                    if (TryLoadFromManagedResources(execAsm))
                        return;
                }

                // Fallback: Optional sibling archive next to EXE (for split distribution mode)
                TryLoadFromExternalSibling();
            }
        }

        private static bool TryLoadFromManagedResources(Assembly asm)
        {
            try
            {
                using (Stream manifestStream = asm.GetManifestResourceStream(ManifestResourceName))
                {
                    if (manifestStream == null) return false;

                    // Verify payload resource exists without copying it into managed RAM
                    var info = asm.GetManifestResourceInfo(PayloadResourceName);
                    if (info == null) return false;

                    using (var reader = new StreamReader(manifestStream, Encoding.UTF8))
                    {
                        ParseManifestText(reader.ReadToEnd());
                    }

                    if (_packageSizes.Count > 0 && _innerFiles.Count > 0)
                    {
                        _useManagedResource = true;
                        _resourceAssembly = asm;
                        return true;
                    }
                }
            }
            catch
            {
                _packageSizes.Clear();
                _innerFiles.Clear();
            }
            return false;
        }

        private static void TryLoadFromExternalSibling()
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string manifestPath = Path.Combine(baseDir, ManifestResourceName);
                string payloadPath = Path.Combine(baseDir, PayloadResourceName);
                if (!File.Exists(manifestPath) || !File.Exists(payloadPath))
                    return;

                ParseManifestText(File.ReadAllText(manifestPath, Encoding.UTF8));
                if (_packageSizes.Count > 0 && _innerFiles.Count > 0)
                {
                    _useManagedResource = false;
                    _externalPayloadPath = payloadPath;
                }
            }
            catch
            {
                _packageSizes.Clear();
                _innerFiles.Clear();
            }
        }

        private static void ParseManifestText(string indexText)
        {
            string[] lines = indexText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string line in lines)
            {
                string[] parts = line.Split('|');
                if (parts.Length == 2 && parts[0] == "TOTAL")
                {
                    long.TryParse(parts[1], out _totalUncompressedBytes);
                }
                else if (parts.Length == 3 && parts[0] == "PKG")
                {
                    long origLen;
                    if (long.TryParse(parts[2], out origLen))
                    {
                        _packageSizes[parts[1].Trim()] = origLen;
                    }
                }
                else if (parts.Length == 6 && parts[0] == "FILE")
                {
                    long st, ln;
                    if (long.TryParse(parts[3], out st) && long.TryParse(parts[4], out ln))
                    {
                        _innerFiles.Add(new SolidInnerFileEntry
                        {
                            PackageName = parts[1].Trim(),
                            RelativePath = parts[2].Trim(),
                            StartOffset = st,
                            Length = ln,
                            ExpectedSha256 = parts[5].Trim()
                        });
                    }
                }
            }

            _innerFiles.Sort(delegate(SolidInnerFileEntry a, SolidInnerFileEntry b)
            {
                return a.StartOffset.CompareTo(b.StartOffset);
            });
        }

        private static Stream OpenPayloadStream()
        {
            if (_useManagedResource && _resourceAssembly != null)
            {
                // .NET returns an UnmanagedMemoryStream backed directly by the memory-mapped PE image (zero heap copy)
                Stream s = _resourceAssembly.GetManifestResourceStream(PayloadResourceName);
                if (s != null) return s;
            }

            if (!string.IsNullOrEmpty(_externalPayloadPath) && File.Exists(_externalPayloadPath))
            {
                return new FileStream(_externalPayloadPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            }

            throw new FileNotFoundException("Gömülü kurulum paketi kaynağı bulunamadı: " + PayloadResourceName);
        }

        public static bool IsSolidBundleLoaded
        {
            get { Initialize(); return _useManagedResource || !string.IsNullOrEmpty(_externalPayloadPath); }
        }

        public static int EmbeddedCount
        {
            get { Initialize(); return _packageSizes.Count; }
        }

        public static bool HasPackage(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            Initialize();
            return _packageSizes.ContainsKey(fileName);
        }

        public static long GetPackageSize(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return 0;
            Initialize();
            long len;
            return _packageSizes.TryGetValue(fileName, out len) ? len : 0;
        }

        public static void PrepareSelectedPackages(
            IEnumerable<string> requiredPackageNames,
            string stagingRoot,
            Action<string> statusCallback,
            CancellationToken ct)
        {
            lock (_sync)
            {
                Initialize();
                if (!IsSolidBundleLoaded)
                    return;

                var neededSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (requiredPackageNames != null)
                {
                    foreach (string name in requiredPackageNames)
                    {
                        if (!string.IsNullOrEmpty(name) && _packageSizes.ContainsKey(name))
                            neededSet.Add(name);
                    }
                }

                if (neededSet.Count == 0)
                    return;

                if (_preparedStagingRoot == stagingRoot && _preparedPackages != null && neededSet.IsSubsetOf(_preparedPackages))
                    return;

                long maxEndOffset = 0;
                foreach (var entry in _innerFiles)
                {
                    if (neededSet.Contains(entry.PackageName) && entry.EndOffset > maxEndOffset)
                    {
                        maxEndOffset = entry.EndOffset;
                    }
                }

                if (maxEndOffset <= 0)
                    return;

                string cacheRoot = Path.Combine(stagingRoot, "_verified_pkgs");
                Directory.CreateDirectory(cacheRoot);

                using (Stream payloadStream = OpenPayloadStream())
                using (var demuxSink = new VerifiedDemuxSink(_innerFiles, neededSet, cacheRoot, maxEndOffset, statusCallback))
                {
                    XzLzma2Decoder.DecodeXzStream(
                        payloadStream,
                        demuxSink,
                        delegate { return ct.IsCancellationRequested || demuxSink.AllNeededCompleted; });

                    if (ct.IsCancellationRequested)
                        return;

                    demuxSink.VerifyAllExtractedComplete();
                }

                if (_preparedStagingRoot != stagingRoot || _preparedPackages == null)
                {
                    _preparedStagingRoot = stagingRoot;
                    _preparedPackages = new HashSet<string>(neededSet, StringComparer.OrdinalIgnoreCase);
                }
                else
                {
                    _preparedPackages.UnionWith(neededSet);
                }
            }
        }

        public static void ExtractPackageToFile(string fileName, string destinationFilePath, string stagingRoot)
        {
            PrepareSelectedPackages(new[] { fileName }, stagingRoot, null, CancellationToken.None);

            string cacheRoot = Path.Combine(stagingRoot, "_verified_pkgs");
            string unpackedFile = Path.Combine(cacheRoot, fileName, fileName);

            if (!File.Exists(unpackedFile))
                throw new FileNotFoundException("Doğrulanmış gömülü paket bulunamadı: " + fileName);

            string destParent = Path.GetDirectoryName(destinationFilePath);
            if (!string.IsNullOrEmpty(destParent) && !Directory.Exists(destParent))
                Directory.CreateDirectory(destParent);

            if (File.Exists(destinationFilePath))
                File.Delete(destinationFilePath);

            File.Move(unpackedFile, destinationFilePath);
        }

        public static void ExtractZipPackageToDirectory(
            string packageFileName,
            string externalFallbackPath,
            string destinationDirectory,
            string stagingRoot)
        {
            Initialize();
            if (!Directory.Exists(destinationDirectory))
                Directory.CreateDirectory(destinationDirectory);

            if (HasPackage(packageFileName) && IsSolidBundleLoaded)
            {
                PrepareSelectedPackages(new[] { packageFileName }, stagingRoot, null, CancellationToken.None);

                string slotDir = Path.Combine(stagingRoot, "_verified_pkgs", packageFileName);
                if (!Directory.Exists(slotDir))
                    throw new DirectoryNotFoundException("Doğrulanmış gömülü arşiv dizini bulunamadı: " + packageFileName);

                MoveDirectoryContents(slotDir, destinationDirectory);
                return;
            }

            if (!string.IsNullOrEmpty(externalFallbackPath) && File.Exists(externalFallbackPath))
            {
                ZipFile.ExtractToDirectory(externalFallbackPath, destinationDirectory);
                return;
            }

            throw new FileNotFoundException("Kurulum arşivi bulunamadı: " + packageFileName);
        }

        private static void MoveDirectoryContents(string sourceDir, string targetDir)
        {
            foreach (string dirPath in Directory.GetDirectories(sourceDir, "*", SearchOption.AllDirectories))
            {
                string rel = dirPath.Substring(sourceDir.Length).TrimStart('\\', '/');
                Directory.CreateDirectory(Path.Combine(targetDir, rel));
            }

            foreach (string filePath in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
            {
                string rel = filePath.Substring(sourceDir.Length).TrimStart('\\', '/');
                string dest = Path.Combine(targetDir, rel);
                string destFolder = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(destFolder) && !Directory.Exists(destFolder))
                    Directory.CreateDirectory(destFolder);
                if (File.Exists(dest)) File.Delete(dest);
                File.Move(filePath, dest);
            }
        }
    }

    internal sealed class VerifiedDemuxSink : Stream
    {
        private readonly List<SolidInnerFileEntry> _entries;
        private readonly HashSet<string> _neededPackages;
        private readonly string _cacheRoot;
        private readonly long _maxNeededEndOffset;
        private readonly Action<string> _statusCallback;
        private readonly HashSet<int> _verifiedIndices = new HashSet<int>();

        private int _entryIdx;
        private long _virtualOffset;
        private FileStream _currentOutFs;
        private SHA256 _currentSha;
        private SolidInnerFileEntry _activeEntry;

        public VerifiedDemuxSink(
            List<SolidInnerFileEntry> entries,
            HashSet<string> neededPackages,
            string cacheRoot,
            long maxNeededEndOffset,
            Action<string> statusCallback)
        {
            _entries = entries;
            _neededPackages = neededPackages;
            _cacheRoot = cacheRoot;
            _maxNeededEndOffset = maxNeededEndOffset;
            _statusCallback = statusCallback;
            _entryIdx = 0;
            _virtualOffset = 0;
        }

        public bool AllNeededCompleted
        {
            get { return _virtualOffset >= _maxNeededEndOffset && _currentOutFs == null; }
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            int pos = offset;
            int remaining = count;

            while (remaining > 0)
            {
                while (_entryIdx < _entries.Count && _virtualOffset >= _entries[_entryIdx].EndOffset)
                {
                    CloseAndVerifyActiveFile();
                    _entryIdx++;
                }

                if (_entryIdx >= _entries.Count)
                {
                    _virtualOffset += remaining;
                    break;
                }

                SolidInnerFileEntry entry = _entries[_entryIdx];

                if (_virtualOffset < entry.StartOffset)
                {
                    long gap = entry.StartOffset - _virtualOffset;
                    int skip = (int)Math.Min(gap, remaining);
                    pos += skip;
                    remaining -= skip;
                    _virtualOffset += skip;
                    continue;
                }

                bool isNeeded = _neededPackages.Contains(entry.PackageName) && !_verifiedIndices.Contains(_entryIdx);
                long entryRemaining = entry.EndOffset - _virtualOffset;
                int chunk = (int)Math.Min(entryRemaining, remaining);

                if (isNeeded)
                {
                    if (_currentOutFs == null)
                    {
                        OpenActiveFile(entry);
                    }
                    _currentOutFs.Write(buffer, pos, chunk);
                    _currentSha.TransformBlock(buffer, pos, chunk, null, 0);
                }

                pos += chunk;
                remaining -= chunk;
                _virtualOffset += chunk;

                if (_virtualOffset == entry.EndOffset)
                {
                    CloseAndVerifyActiveFile();
                    _entryIdx++;
                }
            }
        }

        private void OpenActiveFile(SolidInnerFileEntry entry)
        {
            _activeEntry = entry;
            string safeRel = entry.RelativePath.Replace('/', Path.DirectorySeparatorChar);
            string fullOutPath = Path.Combine(_cacheRoot, entry.PackageName, safeRel);
            string dir = Path.GetDirectoryName(fullOutPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            if (_statusCallback != null)
            {
                _statusCallback(string.Format("Paket doğrulanarak çıkartılıyor: {0}", Path.GetFileName(safeRel)));
            }

            _currentOutFs = new FileStream(fullOutPath, FileMode.Create, FileAccess.Write, FileShare.None);
            _currentSha = SHA256.Create();
        }

        private void CloseAndVerifyActiveFile()
        {
            if (_currentOutFs == null)
                return;

            var entry = _activeEntry;
            int completedIdx = _entryIdx;

            try
            {
                _currentOutFs.Flush();
                _currentOutFs.Dispose();
                _currentOutFs = null;

                _currentSha.TransformFinalBlock(new byte[0], 0, 0);
                string actualSha = BitConverter.ToString(_currentSha.Hash).Replace("-", "");
                _currentSha.Dispose();
                _currentSha = null;
                _activeEntry = null;

                if (!string.Equals(actualSha, entry.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(string.Format(
                        "Paket bütünlük doğrulaması (SHA-256) başarısız oldu: {0} ({1}). Dosya bozulmuş olabilir.",
                        entry.PackageName, entry.RelativePath));
                }

                _verifiedIndices.Add(completedIdx);
            }
            finally
            {
                if (_currentOutFs != null) { try { _currentOutFs.Dispose(); } catch { } _currentOutFs = null; }
                if (_currentSha != null) { try { _currentSha.Dispose(); } catch { } _currentSha = null; }
                _activeEntry = null;
            }
        }

        public void VerifyAllExtractedComplete()
        {
            CloseAndVerifyActiveFile();
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (_neededPackages.Contains(e.PackageName))
                {
                    string fullOutPath = Path.Combine(_cacheRoot, e.PackageName, e.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                    if (!_verifiedIndices.Contains(i) && !File.Exists(fullOutPath))
                    {
                        throw new InvalidDataException("Gömülü paket çıkartılamadı: " + e.PackageName);
                    }
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_currentOutFs != null) { try { _currentOutFs.Dispose(); } catch { } _currentOutFs = null; }
                if (_currentSha != null) { try { _currentSha.Dispose(); } catch { } _currentSha = null; }
            }
            base.Dispose(disposing);
        }

        public override bool CanRead { get { return false; } }
        public override bool CanSeek { get { return false; } }
        public override bool CanWrite { get { return true; } }
        public override long Length { get { throw new NotSupportedException(); } }
        public override long Position { get { return _virtualOffset; } set { throw new NotSupportedException(); } }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
        public override void SetLength(long value) { throw new NotSupportedException(); }
    }
}
