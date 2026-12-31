using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;

namespace Uragirimono.BoothLibrary
{
    [InitializeOnLoad]
    public static class BoothArchive
    {
        static readonly string executable;
        static BoothArchive()
        {
            string script = AssetDatabase.FindAssets("BoothArchive t:MonoScript").Select(AssetDatabase.GUIDToAssetPath)
                .FirstOrDefault(p => Path.GetFileName(p) == "BoothArchive.cs");
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(BoothArchive).Assembly);
            string editorFolder = package != null ? Path.Combine(package.resolvedPath, "Editor") : script != null ? Path.GetDirectoryName(script) : null;
            if (Environment.OSVersion.Platform == PlatformID.Win32NT && editorFolder != null)
            {
                string bundled = Path.GetFullPath(Path.Combine(editorFolder, "ArchiveTools/win-x64/7z.exe"));
                if (File.Exists(bundled + ".bytes") && File.Exists(Path.Combine(Path.GetDirectoryName(bundled), "7z.dll.bytes")))
                {
                    string runtime = Path.Combine(BoothBrowser.UserDir, "ArchiveTools", "26.01", "win-x64");
                    Directory.CreateDirectory(runtime);
                    foreach (string name in new[] { "7z.exe", "7z.dll" })
                    {
                        byte[] bytes = File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(bundled), name + ".bytes"));
                        string target = Path.Combine(runtime, name);
                        if (!File.Exists(target) || !File.ReadAllBytes(target).SequenceEqual(bytes)) File.WriteAllBytes(target, bytes);
                    }
                    executable = Path.Combine(runtime, "7z.exe"); return;
                }
            }
            var directories = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
                .Concat(new[] { "/opt/homebrew/bin", "/usr/local/bin", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip") });
            foreach (var dir in directories.Where(d => !string.IsNullOrEmpty(d)))
                foreach (var name in new[] { "7zz", "7z", "7z.exe" })
                    try { string candidate = Path.Combine(dir, name); if (File.Exists(candidate)) { executable = candidate; return; } } catch (ArgumentException) { }
        }
        static string Quote(string value)
        {
            var quoted = new StringBuilder("\""); int slashes = 0;
            foreach (char c in value)
            {
                if (c == '\\') { slashes++; continue; }
                quoted.Append('\\', c == '"' ? slashes * 2 + 1 : slashes); quoted.Append(c); slashes = 0;
            }
            quoted.Append('\\', slashes * 2); return quoted.Append('"').ToString();
        }
        static Process Start(string arguments)
        {
            if (string.IsNullOrEmpty(executable)) throw new IOException(L.T("압축 엔진을 찾지 못했습니다. Editor 폴더의 ArchiveTools를 확인하세요."));
            var process = new Process { StartInfo = new ProcessStartInfo
            {
                FileName = executable, Arguments = arguments, UseShellExecute = false, CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardOutput = true, RedirectStandardError = true,
                RedirectStandardInput = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            }};
            process.Start(); process.StandardInput.Close(); return process;
        }
        static void Kill(Process process) { try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { } }
        static Task<string> ReadBounded(StreamReader reader)
        {
            return Task.Run(() =>
            {
                var text = new StringBuilder(); var buffer = new char[4096]; int count;
                while ((count = reader.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (text.Length + count > 16 * 1024 * 1024) throw new InvalidDataException(L.T("압축 파일 안의 항목이 너무 많습니다."));
                    text.Append(buffer, 0, count);
                }
                return text.ToString();
            });
        }
        public static List<BoothArchiveOption> List(string path)
        {
            using (var process = Start("l -slt -ba -sccUTF-8 -p- -- " + Quote(Path.GetFullPath(path))))
            {
                var output = ReadBounded(process.StandardOutput); var errors = ReadBounded(process.StandardError);
                if (!process.WaitForExit(30000)) { Kill(process); throw new TimeoutException(L.T("압축 파일을 읽는 시간이 초과되었습니다.")); }
                string text = output.GetAwaiter().GetResult(); errors.GetAwaiter().GetResult();
                if (process.ExitCode != 0) throw new InvalidDataException(L.T("압축 파일을 열 수 없습니다. 손상되었거나 암호가 필요할 수 있습니다."));
                return Parse(text);
            }
        }
        public static List<BoothArchiveOption> Parse(string text)
        {
            var results = new List<BoothArchiveOption>(); int count = 0;
            foreach (var block in Regex.Split(text.Trim(), @"\r?\n\r?\n"))
            {
                if (++count > 20000) throw new InvalidDataException(L.T("압축 파일 안의 항목이 너무 많습니다."));
                var fields = new Dictionary<string, string>();
                foreach (var line in block.Split('\n'))
                {
                    int split = line.IndexOf(" = ", StringComparison.Ordinal);
                    if (split >= 0) fields[line.Substring(0, split)] = line.Substring(split + 3).TrimEnd('\r');
                }
                string name, size, flag; long bytes;
                if (!fields.TryGetValue("Path", out name) || !fields.TryGetValue("Size", out size) || !long.TryParse(size, out bytes) || bytes < 0) continue;
                if ((fields.TryGetValue("Folder", out flag) && flag == "+")
                    || (fields.TryGetValue("Symbolic Link", out flag) && !string.IsNullOrEmpty(flag))
                    || (fields.TryGetValue("Hard Link", out flag) && !string.IsNullOrEmpty(flag))
                    || (fields.TryGetValue("Copy Link", out flag) && !string.IsNullOrEmpty(flag))
                    || (fields.TryGetValue("Alternate Stream", out flag) && flag == "+")) continue;
                if (!BoothDownloads.SafeZipPath(name) || !BoothDownloads.Supported(name)) continue;
                if (fields.TryGetValue("Encrypted", out flag) && flag == "+") throw new InvalidDataException(L.T("암호가 걸린 압축 파일은 지원하지 않습니다."));
                results.Add(new BoothArchiveOption { entry = name, bytes = bytes, nestedZip = BoothDownloads.IsArchive(name) });
            }
            return results.OrderBy(e => e.entry, StringComparer.OrdinalIgnoreCase).ToList();
        }
        public static string Extract(string archivePath, string entryName, CancellationToken token, string destination = null)
        {
            token.ThrowIfCancellationRequested();
            var option = List(archivePath).SingleOrDefault(e => e.entry == entryName);
            if (option == null) throw new FileNotFoundException(L.T("압축 파일 안에서 패키지를 찾지 못했습니다."));
            BoothDownloads.ValidateSize(option.bytes, new FileInfo(archivePath).Length);
            string folder = destination ?? Path.Combine(Path.GetDirectoryName(archivePath), "Packages", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string target = Path.Combine(folder, BoothDownloads.SafeName(entryName));
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var process = Start("x -so -spd -y -bd -bb0 -sccUTF-8 -p- -- " + Quote(Path.GetFullPath(archivePath)) + " " + Quote(entryName)))
            using (timeout.Token.Register(() => Kill(process)))
            {
                timeout.CancelAfter(TimeSpan.FromMinutes(10));
                var errors = ReadBounded(process.StandardError);
                try
                {
                    using (var file = new FileStream(target + ".partial", FileMode.CreateNew))
                    {
                        var buffer = new byte[131072]; long written = 0; int count;
                        while ((count = process.StandardOutput.BaseStream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            timeout.Token.ThrowIfCancellationRequested(); written += count;
                            if (written > option.bytes) throw new InvalidDataException(L.T("압축 파일 크기가 일치하지 않습니다."));
                            file.Write(buffer, 0, count);
                        }
                        timeout.Token.ThrowIfCancellationRequested();
                        if (written != option.bytes) throw new InvalidDataException(L.T("압축 파일 크기가 일치하지 않습니다."));
                    }
                    process.WaitForExit(); errors.GetAwaiter().GetResult(); timeout.Token.ThrowIfCancellationRequested();
                    if (process.ExitCode != 0) throw new InvalidDataException(L.T("압축 파일을 열 수 없습니다. 손상되었거나 암호가 필요할 수 있습니다."));
                    File.Move(target + ".partial", target); BoothDownloads.ValidateContainer(target); return target;
                }
                catch { Kill(process); throw; }
                finally { if (File.Exists(target + ".partial")) File.Delete(target + ".partial"); }
            }
        }
    }
}
