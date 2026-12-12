using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Limpeza
{
    // Servidor mínimo, preso ao próprio computador (127.0.0.1).
    public class Server
    {
        readonly App app;
        readonly string token;
        TcpListener listener;
        int port;
        public DateTime LastPing = DateTime.UtcNow;
        public DateTime? Bye;

        public Server(App app, string token)
        {
            this.app = app;
            this.token = token;
        }

        public int Start()
        {
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
            new Thread(() =>
            {
                while (true)
                {
                    TcpClient client;
                    try { client = listener.AcceptTcpClient(); }
                    catch (SocketException) { return; }
                    catch (ObjectDisposedException) { return; }
                    catch (InvalidOperationException) { return; }
                    ThreadPool.QueueUserWorkItem(_ => Serve(client));
                }
            }) { IsBackground = true }.Start();
            return port;
        }

        public void Stop() { listener.Stop(); }

        static string ReadLine(Stream s)
        {
            var sb = new StringBuilder();
            int b;
            while ((b = s.ReadByte()) >= 0 && b != '\n')
            {
                if (b != '\r') sb.Append((char)b);
                if (sb.Length > 8192) throw new IOException("linha grande demais");
            }
            return sb.ToString();
        }

        void Serve(TcpClient client)
        {
            try
            {
                using (client)
                {
                    client.ReceiveTimeout = client.SendTimeout = 10000;
                    var stream = client.GetStream();
                    var first = ReadLine(stream).Split(' ');
                    if (first.Length < 2) return;
                    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    string line;
                    while ((line = ReadLine(stream)).Length > 0 && headers.Count < 60)
                    {
                        int colon = line.IndexOf(':');
                        if (colon > 0) headers[line.Substring(0, colon)] = line.Substring(colon + 1).Trim();
                    }
                    Reply(stream, first[0], first[1], headers);
                }
            }
            catch (IOException) { } // o navegador fechou a conexão
            catch (SocketException) { }
        }

        void Reply(Stream stream, string method, string target, Dictionary<string, string> headers)
        {
            string host, given;
            if (!headers.TryGetValue("Host", out host) || host != "127.0.0.1:" + port)
            {
                Send(stream, 403, "text/plain", new byte[0]);
                return;
            }

            var parts = target.Split(new[] { '?' }, 2);
            string path = parts[0];
            if (!path.StartsWith("/api/"))
            {
                string name = path == "/" ? "index.html" : path == "/app.js" ? "app.js" : path == "/names.js" ? "names.js" : path == "/app.css" ? "app.css" : path == "/logo.png" ? "logo.png" : null;
                var content = name == null || method != "GET" ? null : Resource(name);
                if (content == null) Send(stream, 404, "text/plain", new byte[0]);
                else Send(stream, 200, name.EndsWith(".js") ? "text/javascript" : name.EndsWith(".css") ? "text/css" : name.EndsWith(".png") ? "image/png" : "text/html", content);
                return;
            }

            if (!headers.TryGetValue("X-Token", out given) || given != token)
            {
                Send(stream, 403, "text/plain", new byte[0]);
                return;
            }

            var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            object result;
            int status = 200;
            try
            {
                var body = ReadBody(stream, headers, json);
                if (path == "/api/ping") { LastPing = DateTime.UtcNow; Bye = null; result = new { ok = true }; }
                else if (path == "/api/bye") { Bye = DateTime.UtcNow; result = new { ok = true }; }
                else
                {
                    var query = new Dictionary<string, string>();
                    if (parts.Length > 1)
                        foreach (var pair in parts[1].Split('&'))
                        {
                            var kv = pair.Split(new[] { '=' }, 2);
                            if (kv.Length == 2) query[kv[0]] = Uri.UnescapeDataString(kv[1]);
                        }
                    result = app.Handle(method, path, query, body);
                    if (result == null) { status = 404; result = new { error = "não existe" }; }
                }
            }
            catch (Exception e)
            {
                status = 500;
                result = new { error = e.Message };
            }
            Send(stream, status, "application/json", Encoding.UTF8.GetBytes(json.Serialize(result)));
        }

        static Dictionary<string, object> ReadBody(Stream stream, Dictionary<string, string> headers, JavaScriptSerializer json)
        {
            string text;
            int length;
            if (!headers.TryGetValue("Content-Length", out text) || !int.TryParse(text, out length) ||
                length <= 0 || length > 1 << 20) return null;
            var buffer = new byte[length];
            int total = 0, read;
            while (total < length && (read = stream.Read(buffer, total, length - total)) > 0) total += read;
            return json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(buffer, 0, total));
        }

        static byte[] Resource(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (s == null) return null;
                var copy = new MemoryStream();
                s.CopyTo(copy);
                return copy.ToArray();
            }
        }

        static void Send(Stream stream, int status, string type, byte[] content)
        {
            var head = "HTTP/1.1 " + status + " X\r\nContent-Type: " + type + "; charset=utf-8\r\n" +
                "Content-Length: " + content.Length + "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n" +
                "Content-Security-Policy: default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; frame-ancestors 'none'\r\n" +
                "Connection: close\r\n\r\n";
            var bytes = Encoding.ASCII.GetBytes(head);
            stream.Write(bytes, 0, bytes.Length);
            stream.Write(content, 0, content.Length);
        }
    }
}
