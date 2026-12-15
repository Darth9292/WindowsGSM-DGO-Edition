using System;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace WindowsGSM.Functions.NuclearOption
{
    /// <summary>
    /// Nuclear Option remote commands. The server listens on TCP game-port + 2
    /// when it was started with -ServerRemoteCommands. One message is a 4-byte
    /// little-endian length followed by UTF-8 JSON.
    /// </summary>
    static class NuclearOptionRemote
    {
        public static int PortFor(string gamePort)
        {
            int port;
            if (!int.TryParse(gamePort, NumberStyles.Integer, CultureInfo.InvariantCulture, out port))
            {
                port = 7777;
            }

            return port + 2;
        }

        public static async Task<RemoteReply> SendAsync(int port, string name, params string[] arguments)
        {
            var command = new JObject
            {
                ["name"] = name,
                ["arguments"] = arguments == null ? new JArray() : new JArray(arguments)
            };
            byte[] body = Encoding.UTF8.GetBytes(command.ToString(Newtonsoft.Json.Formatting.None));
            byte[] length = BitConverter.GetBytes(body.Length);

            using (var client = new TcpClient())
            {
                Task connect = client.ConnectAsync("127.0.0.1", port);
                Task finished = await Task.WhenAny(connect, Task.Delay(4000));
                if (finished != connect)
                {
                    return RemoteReply.Fail("The remote command port " + port + " did not accept a connection. Start the server first.");
                }

                await connect;
                client.ReceiveTimeout = 4000;
                client.SendTimeout = 4000;
                NetworkStream stream = client.GetStream();
                await stream.WriteAsync(length, 0, length.Length);
                await stream.WriteAsync(body, 0, body.Length);

                byte[] statusBytes = await ReadExact(stream, 4);
                byte[] sizeBytes = await ReadExact(stream, 4);
                if (statusBytes == null || sizeBytes == null)
                {
                    return RemoteReply.Fail("The server closed the remote command connection.");
                }

                int status = BitConverter.ToInt32(statusBytes, 0);
                int size = BitConverter.ToInt32(sizeBytes, 0);
                string text = string.Empty;
                if (size > 0 && size < 1024 * 1024)
                {
                    byte[] payload = await ReadExact(stream, size);
                    if (payload != null)
                    {
                        text = Encoding.UTF8.GetString(payload);
                    }
                }

                return new RemoteReply
                {
                    Ok = status == 2000,
                    Status = status,
                    Body = text,
                    Summary = Summary(status, text)
                };
            }
        }

        private static async Task<byte[]> ReadExact(NetworkStream stream, int size)
        {
            return await Task.Run(() =>
            {
                byte[] buffer = new byte[size];
                int got = 0;
                while (got < size)
                {
                    int read = stream.Read(buffer, got, size - got);
                    if (read <= 0)
                    {
                        return null;
                    }

                    got += read;
                }

                return buffer;
            });
        }

        private static string Summary(int status, string body)
        {
            string meaning;
            switch (status)
            {
                case 2000: meaning = "Done"; break;
                case 4000: meaning = "The request was malformed"; break;
                case 4001: meaning = "The request header was rejected"; break;
                case 4002: meaning = "The request length was rejected"; break;
                case 4003: meaning = "The command was not valid JSON"; break;
                case 4004: meaning = "The server does not know that command"; break;
                case 4005: meaning = "The command arguments were rejected"; break;
                case 5000: meaning = "The server hit an internal error"; break;
                case 5001: meaning = "The command failed on the server"; break;
                case 5002: meaning = "The server configuration blocked that command"; break;
                default: meaning = "Status " + status.ToString(CultureInfo.InvariantCulture); break;
            }

            if (string.IsNullOrWhiteSpace(body))
            {
                return meaning;
            }

            return meaning + Environment.NewLine + body;
        }
    }

    sealed class RemoteReply
    {
        public bool Ok;
        public int Status;
        public string Body;
        public string Summary;

        public static RemoteReply Fail(string summary)
        {
            return new RemoteReply { Ok = false, Status = 0, Body = string.Empty, Summary = summary };
        }
    }
}
