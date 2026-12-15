using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

namespace Apollo2Host
{
    internal static class Program
    {
        private static readonly string StateDir = @"C:\ProgramData\ApolloDual";
        private static readonly string TokenFile = @"C:\ProgramData\ApolloDual\control_token.txt";
        private static readonly string AutoOffFlag = @"C:\ProgramData\ApolloDual\auto_privacy_off.flag";
        private static readonly object _privacyLock = new object();
        private static string _pythonExe = "python";
        private static string _privacyScript = "";

        [STAThread]
        private static int Main(string[] args)
        {
            bool createdNew;
            using (var mutex = new Mutex(true, "ApolloDualInstance2Host", out createdNew))
            {
                if (!createdNew)
                {
                    return 0;
                }

                _pythonExe = ResolvePython();
                string appDir = Path.GetDirectoryName(typeof(Program).Assembly.Location);
                _privacyScript = ResolvePrivacyScript(appDir);
                string exePath = args.Length > 0 ? args[0] : Path.Combine(appDir, "sunshine.exe");
                string confPath = args.Length > 1 ? args[1] : Path.Combine(appDir, "config", "apollo2.conf");

                if (!File.Exists(exePath))
                {
                    return 2;
                }

                StartControlHttp();

                string workDir = Path.GetDirectoryName(exePath);
                while (true)
                {
                    DateTime started = DateTime.UtcNow;
                    try
                    {
                        var psi = new ProcessStartInfo
                        {
                            FileName = exePath,
                            Arguments = string.Format("\"{0}\"", confPath),
                            WorkingDirectory = workDir,
                            UseShellExecute = false,
                            CreateNoWindow = true
                        };
                        using (var p = Process.Start(psi))
                        {
                            if (p != null)
                            {
                                p.WaitForExit();
                            }
                        }
                    }
                    catch
                    {
                    }

                    double ranSec = (DateTime.UtcNow - started).TotalSeconds;
                    Thread.Sleep(ranSec < 5.0 ? 5000 : 1500);
                }
            }
        }

        private static string ResolvePrivacyScript(string appDir)
        {
            string env = Environment.GetEnvironmentVariable("APOLLO_PRIVACY_SCRIPT");
            if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;
            string[] candidates = new string[]
            {
                Path.Combine(appDir, "privacy_toggle.py"),
                Path.Combine(appDir, "host", "privacy_toggle.py"),
                Path.GetFullPath(Path.Combine(appDir, "..", "host", "privacy_toggle.py")),
                Path.GetFullPath(Path.Combine(appDir, "..", "..", "host", "privacy_toggle.py"))
            };
            foreach (string c in candidates)
            {
                if (File.Exists(c)) return c;
            }
            return Path.Combine(appDir, "privacy_toggle.py");
        }

        private static string ResolvePython()
        {
            string envPy = Environment.GetEnvironmentVariable("APOLLO_PYTHON_EXE");
            if (!string.IsNullOrEmpty(envPy) && File.Exists(envPy)) return envPy;

            string[] roots = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Python"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Python"),
                @"C:\Python312",
                @"C:\Python311"
            };
            foreach (string r in roots)
            {
                if (!Directory.Exists(r)) continue;
                string direct = Path.Combine(r, "python.exe");
                if (File.Exists(direct)) return direct;
                try
                {
                    string[] dirs = Directory.GetDirectories(r, "Python3*");
                    Array.Sort(dirs);
                    for (int i = dirs.Length - 1; i >= 0; i--)
                    {
                        string cand = Path.Combine(dirs[i], "python.exe");
                        if (File.Exists(cand)) return cand;
                    }
                }
                catch { }
            }

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in pathEnv.Split(';'))
            {
                string d = (dir ?? "").Trim();
                if (string.IsNullOrEmpty(d) || d.IndexOf("WindowsApps", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                string cand = Path.Combine(d, "python.exe");
                if (File.Exists(cand)) return cand;
            }
            return "python.exe";
        }

        private static string ResolveControlToken()
        {
            string envTok = Environment.GetEnvironmentVariable("APOLLO_CONTROL_TOKEN");
            if (!string.IsNullOrEmpty(envTok)) return envTok.Trim();
            try
            {
                if (File.Exists(TokenFile))
                    return File.ReadAllText(TokenFile, Encoding.UTF8).Trim();
            }
            catch { }
            return "";
        }

        private static void StartControlHttp()
        {
            var th = new Thread(() =>
            {
                try
                {
                    var listener = new HttpListener();
                    listener.Prefixes.Add("http://+:48995/");
                    listener.Start();
                    while (true)
                    {
                        var ctx = listener.GetContext();
                        ThreadPool.QueueUserWorkItem(_ => HandleRequest(ctx));
                    }
                }
                catch
                {
                }
            });
            th.IsBackground = true;
            th.Start();
        }

        private static void HandleRequest(HttpListenerContext ctx)
        {
            string body = "{\"ok\":false,\"error\":\"unknown\"}";
            int code = 200;
            try
            {
                string tok = ctx.Request.QueryString["token"] ?? ctx.Request.Headers["X-Token"] ?? "";
                string expected = ResolveControlToken();
                if (string.IsNullOrEmpty(expected) || tok != expected)
                {
                    code = 403;
                    body = "{\"ok\":false,\"error\":\"unauthorized\"}";
                }
                else
                {
                    string path = (ctx.Request.Url.AbsolutePath ?? "/").ToLowerInvariant();
                    if (path == "/status")
                    {
                        body = RunPrivacy("--status");
                    }
                    else if (path == "/privacy")
                    {
                        string mode = (ctx.Request.QueryString["mode"] ?? "toggle").ToLowerInvariant();
                        if (mode == "auto_on")
                        {
                            ThreadPool.QueueUserWorkItem(_ => RunPrivacy("--auto-on"));
                            body = "{\"ok\":true,\"queued\":\"auto_on\"}";
                        }
                        else if (mode == "auto_off")
                        {
                            ThreadPool.QueueUserWorkItem(_ => RunPrivacy("--auto-off"));
                            body = "{\"ok\":true,\"queued\":\"auto_off\"}";
                        }
                        else if (mode == "on") body = RunPrivacy("--on");
                        else if (mode == "off") body = RunPrivacy("--off");
                        else body = RunPrivacy("--toggle");
                    }
                    else if (path == "/autoprivacy")
                    {
                        string mode = (ctx.Request.QueryString["mode"] ?? "on").ToLowerInvariant();
                        Directory.CreateDirectory(StateDir);
                        if (mode == "off")
                        {
                            File.WriteAllText(AutoOffFlag, "0");
                        }
                        else if (File.Exists(AutoOffFlag))
                        {
                            File.Delete(AutoOffFlag);
                        }
                        body = string.Format("{{\"ok\":true,\"auto_privacy\":{0}}}", mode != "off" ? "true" : "false");
                    }
                    else
                    {
                        code = 404;
                    }
                }
            }
            catch (Exception ex)
            {
                code = 500;
                body = "{\"ok\":false,\"error\":\"" + ex.Message.Replace("\"", "'") + "\"}";
            }

            try
            {
                byte[] buf = Encoding.UTF8.GetBytes(body);
                ctx.Response.StatusCode = code;
                ctx.Response.ContentType = "application/json; charset=utf-8";
                ctx.Response.ContentLength64 = buf.Length;
                ctx.Response.OutputStream.Write(buf, 0, buf.Length);
                ctx.Response.OutputStream.Close();
            }
            catch
            {
            }
        }

        private static string RunPrivacy(string flag)
        {
            lock (_privacyLock)
            {
                try
                {
                    var p = Process.Start(new ProcessStartInfo
                    {
                        FileName = _pythonExe,
                        Arguments = string.Format("\"{0}\" {1}", _privacyScript, flag),
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    });
                    string outTxt = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(15000);
                    if (!string.IsNullOrEmpty(outTxt)) return outTxt.Trim();
                }
                catch (Exception ex)
                {
                    return "{\"ok\":false,\"error\":\"" + ex.Message.Replace("\"", "'") + "\"}";
                }
                return "{\"ok\":false,\"error\":\"empty\"}";
            }
        }
    }
}
