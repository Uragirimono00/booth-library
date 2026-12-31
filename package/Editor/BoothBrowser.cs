using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Uragirimono.BoothLibrary
{
    /// <summary>
    /// 설치된 크로뮴 계열 브라우저를 전용 프로필로 띄우고, 그 창이 보고 있는 페이지에 스크립트를 보낸다.
    /// 로그인은 사용자가 그 창에서 직접 하고, 로그인 정보는 브라우저 프로필 폴더에만 남는다.
    /// </summary>
    public sealed class BoothBrowser : IDisposable
    {
        [Serializable] class TargetList { public Target[] items; }
        [Serializable] class Target { public string id; public string type; public string url; public string webSocketDebuggerUrl; }
        [Serializable] class VersionInfo { public string webSocketDebuggerUrl; }
        [Serializable] class IdOnly { public int id; }
        [Serializable] class EvalResp { public EvalResult result; public CdpError error; }
        [Serializable] class EvalResult { public Remote result; public ExceptionDetails exceptionDetails; }
        [Serializable] class Remote { public string type; public string value; public string description; }
        [Serializable] class ExceptionDetails { public string text; public Remote exception; }
        [Serializable] class CdpError { public string message; }
        [Serializable] class DownloadEvent { public string method; public DownloadEventData @params; }
        [Serializable] class DownloadEventData { public string guid, suggestedFilename, state, filePath; public double totalBytes, receivedBytes; }
        public sealed class DownloadResult { public string path, name; public long bytes; }

        // 브라우저의 로컬 HTTP 포트만 읽는다. 시스템 프록시나 에디터의 HTTP 초기화에 의존하지 않는다.
        static Task<string> GetLocalJson(int port, string endpoint)
        {
            return Task.Run(() =>
            {
                using (var client = new TcpClient())
                {
                    var connect = client.BeginConnect("127.0.0.1", port, null, null);
                    using (var ready = connect.AsyncWaitHandle)
                        if (!ready.WaitOne(3000)) throw new TimeoutException(L.T("브라우저 응답 시간 초과"));
                    client.EndConnect(connect);
                    client.ReceiveTimeout = 3000;
                    client.SendTimeout = 3000;
                    using (var stream = client.GetStream())
                    {
                        var request = Encoding.ASCII.GetBytes("GET " + endpoint + " HTTP/1.1\r\nHost: 127.0.0.1:" + port + "\r\nConnection: close\r\n\r\n");
                        stream.Write(request, 0, request.Length);
                        var headerBytes = new System.Collections.Generic.List<byte>();
                        while (headerBytes.Count < 32768)
                        {
                            int value = stream.ReadByte();
                            if (value < 0) throw new IOException(L.T("브라우저 응답이 잘림"));
                            headerBytes.Add((byte)value);
                            int n = headerBytes.Count;
                            if (n >= 4 && headerBytes[n - 4] == 13 && headerBytes[n - 3] == 10 && headerBytes[n - 2] == 13 && headerBytes[n - 1] == 10) break;
                        }
                        var headers = Encoding.ASCII.GetString(headerBytes.ToArray());
                        if (!headers.StartsWith("HTTP/1.1 200")) throw new IOException(L.T("브라우저 응답 오류"));
                        int length = -1;
                        foreach (var line in headers.Split(new[] { "\r\n" }, StringSplitOptions.None))
                            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) int.TryParse(line.Substring(15).Trim(), out length);
                        if (length < 0 || length > 8 * 1024 * 1024) throw new IOException(L.T("브라우저 응답 길이 오류"));
                        var body = new byte[length];
                        int offset = 0;
                        while (offset < length)
                        {
                            int read = stream.Read(body, offset, length - offset);
                            if (read <= 0) throw new IOException(L.T("브라우저 응답이 잘림"));
                            offset += read;
                        }
                        return Encoding.UTF8.GetString(body);
                    }
                }
            });
        }

        Process _proc;
        FileStream profileLease;
        int _port;
        ClientWebSocket _ws;
        int _nextId;

        public static string UserDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BoothLibrary"); }
        }

        /// <summary>브라우저마다 프로필을 따로 둔다 (서로 다른 브라우저가 같은 프로필을 쓰면 깨진다). Edge 는 이 폴더, 나머지는 "-이름"을 붙인 폴더.</summary>
        public static string ProfileRoot { get { return Path.Combine(UserDir, "BrowserProfile"); } }

        public sealed class Info
        {
            public string id, label, path;
            public string ProfileDir { get { return id == "edge" ? ProfileRoot : ProfileRoot + "-" + id; } }
        }

        const string PrefKey = "BoothLibrary.browser";
        const string CustomPrefix = "custom:";

        static List<Info> _installed;

        /// <summary>이 PC 에서 쓸 수 있는 브라우저. 원격 디버깅 포트를 여는 크로뮴 계열만 된다.</summary>
        public static List<Info> Installed()
        {
            if (_installed != null) return _installed;
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roots = new[] { pf, pf86, local };
            var list = new List<Info>();
            Action<string, string, string, string> add = (id, label, winRelative, mac) =>
            {
                foreach (var root in roots)
                {
                    if (string.IsNullOrEmpty(root)) continue;
                    var p = Path.Combine(root, winRelative);
                    if (!File.Exists(p)) continue;
                    list.Add(new Info { id = id, label = label, path = p });
                    return;
                }
                if (File.Exists(mac)) list.Add(new Info { id = id, label = label, path = mac });
            };
            add("edge", "Edge", @"Microsoft\Edge\Application\msedge.exe", "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge");
            add("chrome", "Chrome", @"Google\Chrome\Application\chrome.exe", "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome");
            add("whale", "Whale", @"Naver\Naver Whale\Application\whale.exe", "/Applications/Whale.app/Contents/MacOS/Whale");
            add("brave", "Brave", @"BraveSoftware\Brave-Browser\Application\brave.exe", "/Applications/Brave Browser.app/Contents/MacOS/Brave Browser");
            add("vivaldi", "Vivaldi", @"Vivaldi\Application\vivaldi.exe", "/Applications/Vivaldi.app/Contents/MacOS/Vivaldi");
            _installed = list;
            return list;
        }

        static Info CustomInfo(string path)
        {
            var name = Path.GetFileNameWithoutExtension(path) ?? "browser";
            var safe = new StringBuilder();
            foreach (var c in name) safe.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-');
            return new Info { id = "custom-" + safe, label = name, path = path };
        }

        /// <summary>고른 브라우저. 고른 적이 없거나 지워졌으면 설치된 것 가운데 첫째.</summary>
        public static Info Selected
        {
            get
            {
                var pref = EditorPrefs.GetString(PrefKey, "");
                if (pref.StartsWith(CustomPrefix))
                {
                    var p = pref.Substring(CustomPrefix.Length);
                    if (File.Exists(p)) return CustomInfo(p);
                }
                var list = Installed();
                foreach (var b in list) if (b.id == pref) return b;
                return list.Count > 0 ? list[0] : null;
            }
        }

        public static bool IsCustomSelected
        {
            get
            {
                var pref = EditorPrefs.GetString(PrefKey, "");
                return pref.StartsWith(CustomPrefix) && File.Exists(pref.Substring(CustomPrefix.Length));
            }
        }

        public static void Select(Info browser)
        {
            EditorPrefs.SetString(PrefKey, browser.id);
        }

        public static void SelectCustom(string exePath)
        {
            EditorPrefs.SetString(PrefKey, CustomPrefix + exePath);
        }

        public static async Task<BoothBrowser> Launch(string url, bool headless, string profileDir, CancellationToken ct, Info browser = null)
        {
            if (browser == null) browser = Selected;
            if (browser == null) throw new InvalidOperationException(L.T("쓸 수 있는 브라우저를 찾지 못했습니다. 브라우저 메뉴에서 직접 골라 주세요."));
            var exe = browser.path;
            if (string.IsNullOrEmpty(profileDir)) profileDir = browser.ProfileDir;
            Directory.CreateDirectory(profileDir);
            var portFile = Path.Combine(profileDir, "DevToolsActivePort");

            var b = new BoothBrowser();
            try { b.profileLease = new FileStream(Path.Combine(profileDir, "booth-library.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { throw new IOException(L.T("다른 Unity 프로젝트에서 이 브라우저를 사용 중입니다. 작업이 끝난 뒤 다시 시도하세요.")); }
            try
            {
            int port = ReadPort(portFile);
            bool reused = port > 0 && await Responds(port);
            if (!reused)
            {
                try { File.Delete(portFile); } catch { }
                var args = "--user-data-dir=\"" + profileDir + "\" --remote-debugging-port=0 --no-first-run --no-default-browser-check --disable-background-mode --window-size=1000,820 ";
                args += headless ? "--headless=new " + url : "--app=" + url;
                b._proc = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = headless, WindowStyle = headless ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal });
                var until = DateTime.UtcNow.AddSeconds(25);
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    port = ReadPort(portFile);
                    if (port > 0 && await Responds(port)) break;
                    if (DateTime.UtcNow > until) throw new TimeoutException(L.T("브라우저가 열리지 않았습니다."));
                    await Task.Delay(200);
                }
            }
            b._port = port;
            await b.Attach(ct);
            if (reused) await b.Navigate(url);
            return b;
            }
            catch { b.Dispose(); throw; }
        }

        static int ReadPort(string portFile)
        {
            try
            {
                if (!File.Exists(portFile)) return 0;
                using (var fs = new FileStream(portFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs))
                {
                    int port;
                    return int.TryParse((sr.ReadLine() ?? "").Trim(), out port) ? port : 0;
                }
            }
            catch
            {
                return 0;
            }
        }

        static async Task<bool> Responds(int port)
        {
            try
            {
                var text = await GetLocalJson(port, "/json/version");
                return text.Contains("webSocketDebuggerUrl");
            }
            catch
            {
                return false;
            }
        }

        async Task Attach(CancellationToken ct)
        {
            var until = DateTime.UtcNow.AddSeconds(10);
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                Target page = null;
                try
                {
                    var json = await GetLocalJson(_port, "/json/list");
                    var list = JsonUtility.FromJson<TargetList>("{\"items\":" + json + "}");
                    if (list != null && list.items != null)
                        foreach (var t in list.items)
                        {
                            if (t.type != "page" || string.IsNullOrEmpty(t.webSocketDebuggerUrl)) continue;
                            if (page == null || (t.url ?? "").Contains("booth.pm")) page = t;
                        }
                }
                catch { }
                if (page != null)
                {
                    _ws = new ClientWebSocket();
                    await _ws.ConnectAsync(new Uri(page.webSocketDebuggerUrl), ct);
                    return;
                }
                if (DateTime.UtcNow > until) throw new TimeoutException(L.T("브라우저 창에 연결하지 못했습니다."));
                await Task.Delay(250);
            }
        }

        public bool Alive
        {
            get { return _ws != null && _ws.State == WebSocketState.Open; }
        }

        async Task<string> Call(ClientWebSocket ws, string method, string paramsJson, int timeoutMs)
        {
            int id = ++_nextId;
            var msg = "{\"id\":" + id + ",\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            using (var cts = new CancellationTokenSource(timeoutMs))
            {
                await ws.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(msg)), WebSocketMessageType.Text, true, cts.Token);
                var buffer = new byte[1 << 16];
                while (true)
                {
                    using (var ms = new MemoryStream())
                    {
                        WebSocketReceiveResult r;
                        do
                        {
                            r = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), cts.Token);
                            if (r.MessageType == WebSocketMessageType.Close) throw new IOException(L.T("브라우저 창이 닫혔습니다."));
                            ms.Write(buffer, 0, r.Count);
                        } while (!r.EndOfMessage);
                        var text = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                        // 요청한 번호의 답만 받고, 그 밖의 알림은 흘려보낸다.
                        var idOnly = JsonUtility.FromJson<IdOnly>(text);
                        if (idOnly == null || idOnly.id != id) continue;
                        return text;
                    }
                }
            }
        }

        /// <summary>페이지에서 식을 실행한다. 식은 문자열을 돌려줘야 한다.</summary>
        public async Task<string> Eval(string expression, bool awaitPromise = false, int timeoutMs = 30000)
        {
            var p = "{\"expression\":" + Quote(expression) + ",\"awaitPromise\":" + (awaitPromise ? "true" : "false") + ",\"returnByValue\":true}";
            var text = await Call(_ws, "Runtime.evaluate", p, timeoutMs);
            var r = JsonUtility.FromJson<EvalResp>(text);
            if (r == null) throw new IOException(L.T("브라우저 응답을 읽지 못했습니다."));
            if (r.error != null && !string.IsNullOrEmpty(r.error.message)) throw new IOException(r.error.message);
            if (r.result == null) return null;
            var ex = r.result.exceptionDetails;
            if (ex != null && !string.IsNullOrEmpty(ex.text))
                throw new IOException(L.T("페이지 스크립트 오류: ") + (ex.exception != null && !string.IsNullOrEmpty(ex.exception.description) ? ex.exception.description : ex.text));
            return r.result.result != null ? r.result.result.value : null;
        }

        public Task Navigate(string url)
        {
            return Call(_ws, "Page.navigate", "{\"url\":" + Quote(url) + "}", 15000);
        }

        /// <summary>로그인된 브라우저가 파일을 저장하게 한다. 인증 정보와 임시 URL은 밖으로 내보내지 않는다.</summary>
        public async Task<DownloadResult> DownloadFile(string url, string directory, Action<double, double> progress, CancellationToken token)
        {
            Directory.CreateDirectory(directory);
            var json = await GetLocalJson(_port, "/json/version");
            var version = JsonUtility.FromJson<VersionInfo>(json);
            using (var socket = new ClientWebSocket())
            {
                await socket.ConnectAsync(new Uri(version.webSocketDebuggerUrl), token);
                var response = await Call(socket, "Browser.setDownloadBehavior", "{\"behavior\":\"allowAndName\",\"downloadPath\":" + Quote(Path.GetFullPath(directory)) + ",\"eventsEnabled\":true}", 10000);
                var error = JsonUtility.FromJson<EvalResp>(response);
                if (error != null && error.error != null && !string.IsNullOrEmpty(error.error.message)) throw new IOException(error.error.message);
                await Navigate(url);
                string guid = null, filename = null;
                var deadline = DateTime.UtcNow.AddMinutes(30);
                while (DateTime.UtcNow < deadline)
                {
                    token.ThrowIfCancellationRequested();
                    string message;
                    using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        timeout.CancelAfter(guid == null ? 45000 : 120000);
                        try { message = await ReceiveMessage(socket, timeout.Token); }
                        catch (OperationCanceledException)
                        {
                            token.ThrowIfCancellationRequested();
                            throw new TimeoutException(L.T("다운로드 응답 시간이 지났습니다. 로그인과 구매 권한을 확인해 주세요."));
                        }
                    }
                    var notification = JsonUtility.FromJson<DownloadEvent>(message);
                    if (notification == null || notification.@params == null) continue;
                    var data = notification.@params;
                    if (notification.method == "Browser.downloadWillBegin" && guid == null)
                    {
                        Guid parsed;
                        if (!Guid.TryParse(data.guid, out parsed)) throw new IOException(L.T("다운로드 파일 정보를 읽지 못했습니다."));
                        guid = data.guid;
                        filename = data.suggestedFilename;
                    }
                    if (notification.method != "Browser.downloadProgress" || data.guid != guid) continue;
                    if (progress != null) progress(data.receivedBytes, data.totalBytes);
                    if (data.state == "canceled") throw new IOException(L.T("브라우저에서 다운로드가 취소되었습니다."));
                    if (data.state != "completed") continue;
                    var file = Path.Combine(directory, guid);
                    for (int i = 0; i < 30 && !File.Exists(file); i++) await Task.Delay(100, token);
                    if (!File.Exists(file)) throw new IOException(L.T("다운로드한 파일을 찾지 못했습니다."));
                    return new DownloadResult { path = file, name = filename, bytes = new FileInfo(file).Length };
                }
                throw new TimeoutException(L.T("다운로드 제한 시간이 지났습니다."));
            }
        }

        static async Task<string> ReceiveMessage(ClientWebSocket socket, CancellationToken token)
        {
            var buffer = new byte[65536];
            using (var output = new MemoryStream())
            {
                WebSocketReceiveResult part;
                do
                {
                    part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                    if (part.MessageType == WebSocketMessageType.Close) throw new IOException(L.T("브라우저 창이 닫혔습니다."));
                    output.Write(buffer, 0, part.Count);
                    if (output.Length > 2 * 1024 * 1024) throw new IOException(L.T("다운로드 파일 정보를 읽지 못했습니다."));
                } while (!part.EndOfMessage);
                return Encoding.UTF8.GetString(output.ToArray());
            }
        }

        /// <summary>띄운 브라우저를 닫는다.</summary>
        public async Task Close()
        {
            try
            {
                var text = await GetLocalJson(_port, "/json/version");
                var v = JsonUtility.FromJson<VersionInfo>(text);
                if (v != null && !string.IsNullOrEmpty(v.webSocketDebuggerUrl))
                {
                    using (var bws = new ClientWebSocket())
                    using (var cts = new CancellationTokenSource(3000))
                    {
                        await bws.ConnectAsync(new Uri(v.webSocketDebuggerUrl), cts.Token);
                        var msg = "{\"id\":1,\"method\":\"Browser.close\",\"params\":{}}";
                        await bws.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(msg)), WebSocketMessageType.Text, true, cts.Token);
                        await Task.Delay(300);
                    }
                }
            }
            catch { }
            if (_proc != null)
            {
                for (int i = 0; i < 20 && !Exited(); i++) await Task.Delay(100);
            }
            Dispose();
        }

        bool Exited()
        {
            try { return _proc == null || _proc.HasExited; }
            catch { return true; }
        }

        public void Dispose()
        {
            try { if (_ws != null) _ws.Dispose(); } catch { }
            _ws = null;
            try
            {
                // 이 도구가 띄운 프로세스만 끝낸다.
                if (_proc != null && !_proc.HasExited) _proc.Kill();
            }
            catch { }
            try { if (_proc != null) _proc.Dispose(); } catch { }
            _proc = null;
            if (profileLease != null) { profileLease.Dispose(); profileLease = null; }
        }

        public static string Quote(string s)
        {
            var sb = new StringBuilder(s.Length + 16);
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20 || c == '\u2028' || c == '\u2029') sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }
}
