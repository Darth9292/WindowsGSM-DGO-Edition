using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsGSM.Functions.DayZ
{
    /// <summary>
    /// One BattlEye RCon session. All socket work happens on the thread that calls Run.
    /// </summary>
    public sealed class BattlEyeRCon : IDisposable
    {
        public sealed class Reply
        {
            public bool Sent { get; set; }
            public bool Answered { get; set; }
            public string Text { get; set; }
        }

        private sealed class Pending
        {
            public string Command;
            public int TimeoutMs;
            public byte Sequence;
            public DateTime SentUtc;
            public string[] Parts;
            public int Got;
            public readonly TaskCompletionSource<Reply> Done = new TaskCompletionSource<Reply>();
        }

        private static readonly uint[] CrcTable = BuildCrcTable();

        private readonly Queue<Pending> _outgoing = new Queue<Pending>();
        private readonly object _gate = new object();
        private readonly Dictionary<byte, string> _seenMessages = new Dictionary<byte, string>();
        private UdpClient _udp;
        private IPEndPoint _peer;
        private Pending _inflight;
        private bool _accepting;
        private int _sequence;
        private DateTime _lastCommandUtc = DateTime.MinValue;

        public bool LoggedIn
        {
            get
            {
                lock (_gate)
                {
                    return _accepting;
                }
            }
        }

        public event Action<string> ServerMessage;

        public void Say(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            string clean = text.Replace("\r", " ").Replace("\n", " ").Trim();
            if (clean.Length > 200)
            {
                clean = clean.Substring(0, 200);
            }

            Submit("say -1 " + clean, 8000);
        }

        public Task<Reply> Submit(string command, int timeoutMs)
        {
            var pending = new Pending
            {
                Command = command ?? string.Empty,
                TimeoutMs = timeoutMs < 500 ? 500 : timeoutMs
            };

            lock (_gate)
            {
                if (!_accepting)
                {
                    pending.Done.TrySetResult(new Reply { Text = "RCon is not connected." });
                    return pending.Done.Task;
                }

                if (_outgoing.Count >= 32)
                {
                    pending.Done.TrySetResult(new Reply { Text = "RCon is busy. Wait for the last command to finish." });
                    return pending.Done.Task;
                }

                _outgoing.Enqueue(pending);
            }

            return pending.Done.Task;
        }

        public void Run(string host, int port, string password, CancellationToken cancel, Action<string> log, int waitSeconds)
        {
            Run(host, port, password, cancel, log, waitSeconds, true);
        }

        public void Run(string host, int port, string password, CancellationToken cancel, Action<string> log, int waitSeconds, bool bindLocal)
        {
            if (waitSeconds < 2)
            {
                waitSeconds = 2;
            }

            IPAddress address;
            if (!IPAddress.TryParse(host, out address))
            {
                IPAddress[] resolved = Dns.GetHostAddresses(host);
                address = resolved.Length == 0 ? IPAddress.Loopback : resolved[0];
            }

            _peer = new IPEndPoint(address, port);
            using (_udp = Open(address, bindLocal))
            {
                // Do not Connect(). On a machine with more than one address, BattlEye can
                // answer from a different source than the address it was dialed on, and a
                // connected socket throws that reply away.
                _udp.Client.ReceiveTimeout = 1000;
                byte[] login = Build(Prefix(0x00, Encoding.ASCII.GetBytes(password ?? string.Empty)));
                DateTime deadline = DateTime.UtcNow.AddSeconds(waitSeconds);
                DateTime nextSend = DateTime.MinValue;
                while (DateTime.UtcNow < deadline)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (DateTime.UtcNow >= nextSend)
                    {
                        Send(login);
                        nextSend = DateTime.UtcNow.AddSeconds(2);
                    }

                    byte[] packet = ReceiveOrNull(true);
                    if (packet == null)
                    {
                        continue;
                    }

                    byte type;
                    byte[] payload;
                    if (!TryUnwrap(packet, out type, out payload) || type != 0x00 || payload.Length < 1)
                    {
                        continue;
                    }

                    if (payload[0] != 0x01)
                    {
                        throw new InvalidOperationException("BattlEye refused the RCon password.");
                    }

                    lock (_gate)
                    {
                        _accepting = true;
                    }

                    if (log != null)
                    {
                        log("RCon logged in on " + host + ":" + port + ".");
                    }

                    Pump(cancel);
                    return;
                }

                throw new TimeoutException("BattlEye RCon did not answer on port " + port + ".");
            }
        }

        private static UdpClient Open(IPAddress address, bool bindLocal)
        {
            // Binding the socket to a tunnel address sends the packet out that tunnel.
            // Loopback, and any dial that opts out, stays unbound.
            if (bindLocal && address != null && address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address))
            {
                try
                {
                    return new UdpClient(new IPEndPoint(address, 0));
                }
                catch (SocketException)
                {
                }
            }

            return new UdpClient(AddressFamily.InterNetwork);
        }

        public void Dispose()
        {
            UdpClient udp = _udp;
            if (udp != null)
            {
                try
                {
                    udp.Close();
                }
                catch (SocketException)
                {
                }
            }
        }

        private void Pump(CancellationToken cancel)
        {
            try
            {
                while (!cancel.IsCancellationRequested)
                {
                    FlushOutgoing();
                    byte[] packet = ReceiveOrNull(false);
                    if (packet == null)
                    {
                        continue;
                    }

                    byte type;
                    byte[] payload;
                    if (!TryUnwrap(packet, out type, out payload))
                    {
                        continue;
                    }

                    if (type == 0x02 && payload.Length >= 1)
                    {
                        byte seq = payload[0];
                        Acknowledge(seq);
                        string text = payload.Length == 1 ? string.Empty : Encoding.UTF8.GetString(payload, 1, payload.Length - 1);
                        if (IsRepeat(seq, text))
                        {
                            continue;
                        }

                        Action<string> handler = ServerMessage;
                        if (handler != null && text.Length > 0)
                        {
                            handler(text);
                        }
                    }
                    else if (type == 0x01 && payload.Length >= 1)
                    {
                        AcceptReply(payload);
                        FlushOutgoing();
                    }
                }
            }
            finally
            {
                FailAll("RCon disconnected.");
            }
        }

        private void FlushOutgoing()
        {
            if (_inflight != null)
            {
                int limit = _inflight.TimeoutMs > 0 ? _inflight.TimeoutMs : 8000;
                if ((DateTime.UtcNow - _inflight.SentUtc).TotalMilliseconds < limit)
                {
                    return;
                }

                string partial = Join(_inflight.Parts);
                bool any = _inflight.Got > 0;
                Finish(_inflight, new Reply
                {
                    Sent = true,
                    Answered = any,
                    Text = any ? partial + "\n(The rest of the reply did not arrive.)" : string.Empty
                });
            }

            if (_inflight != null)
            {
                return;
            }

            Pending next;
            lock (_gate)
            {
                if (!_accepting)
                {
                    return;
                }

                next = _outgoing.Count > 0 ? _outgoing.Dequeue() : null;
            }

            if (next == null && (DateTime.UtcNow - _lastCommandUtc).TotalSeconds >= 30)
            {
                next = new Pending { Command = string.Empty, TimeoutMs = 2000 };
            }

            if (next == null)
            {
                return;
            }

            Transmit(next);
        }

        private void Transmit(Pending pending)
        {
            byte seq = (byte)_sequence;
            _sequence = (_sequence + 1) & 0xFF;
            pending.Sequence = seq;
            pending.SentUtc = DateTime.UtcNow;
            _inflight = pending;

            byte[] commandBytes = Encoding.UTF8.GetBytes(pending.Command ?? string.Empty);
            byte[] body = new byte[commandBytes.Length + 1];
            body[0] = seq;
            if (commandBytes.Length > 0)
            {
                Buffer.BlockCopy(commandBytes, 0, body, 1, commandBytes.Length);
            }

            byte[] packet = Build(Prefix(0x01, body));
            Send(packet);
            _lastCommandUtc = DateTime.UtcNow;
        }

        private void AcceptReply(byte[] payload)
        {
            if (_inflight == null || payload[0] != _inflight.Sequence)
            {
                return;
            }

            if (payload.Length >= 4 && payload[1] == 0x00 && payload[2] >= 1 && payload[2] <= 32 && payload[3] < payload[2])
            {
                int total = payload[2];
                int index = payload[3];
                if (_inflight.Parts == null || _inflight.Parts.Length != total)
                {
                    _inflight.Parts = new string[total];
                    _inflight.Got = 0;
                }

                if (_inflight.Parts[index] == null)
                {
                    _inflight.Parts[index] = payload.Length == 4
                        ? string.Empty
                        : Encoding.UTF8.GetString(payload, 4, payload.Length - 4);
                    _inflight.Got++;
                }

                if (_inflight.Got >= total)
                {
                    Finish(_inflight, new Reply { Sent = true, Answered = true, Text = Join(_inflight.Parts) });
                }

                return;
            }

            string text = payload.Length == 1 ? string.Empty : Encoding.UTF8.GetString(payload, 1, payload.Length - 1);
            Finish(_inflight, new Reply { Sent = true, Answered = true, Text = text });
        }

        private void Finish(Pending pending, Reply reply)
        {
            if (!ReferenceEquals(_inflight, pending))
            {
                pending.Done.TrySetResult(reply);
                return;
            }

            _inflight = null;
            pending.Done.TrySetResult(reply);
        }

        private void FailAll(string reason)
        {
            Pending current = _inflight;
            _inflight = null;
            List<Pending> queued;
            lock (_gate)
            {
                _accepting = false;
                queued = new List<Pending>(_outgoing);
                _outgoing.Clear();
            }

            if (current != null)
            {
                current.Done.TrySetResult(new Reply { Sent = true, Text = reason });
            }

            foreach (Pending pending in queued)
            {
                pending.Done.TrySetResult(new Reply { Text = reason });
            }
        }

        private static string Join(string[] parts)
        {
            if (parts == null)
            {
                return string.Empty;
            }

            var builder = new StringBuilder();
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] != null)
                {
                    builder.Append(parts[i]);
                }
            }

            return builder.ToString();
        }

        private void Acknowledge(byte seq)
        {
            byte[] packet = Build(Prefix(0x02, new[] { seq }));
            Send(packet);
        }

        private void Send(byte[] packet)
        {
            if (_udp == null || _peer == null || packet == null)
            {
                return;
            }

            try
            {
                _udp.Send(packet, packet.Length, _peer);
            }
            catch (SocketException ex)
            {
                if (ex.SocketErrorCode != SocketError.ConnectionReset && ex.SocketErrorCode != SocketError.ConnectionAborted)
                {
                    throw;
                }
            }
        }

        private bool IsRepeat(byte seq, string text)
        {
            lock (_gate)
            {
                string previous;
                if (_seenMessages.TryGetValue(seq, out previous) && previous == text)
                {
                    return true;
                }

                _seenMessages[seq] = text;
                return false;
            }
        }

        private byte[] ReceiveOrNull(bool starting)
        {
            try
            {
                IPEndPoint remote = null;
                return _udp.Receive(ref remote);
            }
            catch (SocketException ex)
            {
                if (ex.SocketErrorCode == SocketError.TimedOut)
                {
                    return null;
                }

                if (starting && (ex.SocketErrorCode == SocketError.ConnectionReset || ex.SocketErrorCode == SocketError.ConnectionAborted))
                {
                    Thread.Sleep(500);
                    return null;
                }

                throw;
            }
        }

        private static byte[] Prefix(byte type, byte[] rest)
        {
            byte[] body = new byte[2 + (rest == null ? 0 : rest.Length)];
            body[0] = 0xFF;
            body[1] = type;
            if (rest != null && rest.Length > 0)
            {
                Buffer.BlockCopy(rest, 0, body, 2, rest.Length);
            }

            return body;
        }

        private static byte[] Build(byte[] fromMarker)
        {
            uint crc = Crc(fromMarker);
            byte[] packet = new byte[6 + fromMarker.Length];
            packet[0] = (byte)'B';
            packet[1] = (byte)'E';
            packet[2] = (byte)crc;
            packet[3] = (byte)(crc >> 8);
            packet[4] = (byte)(crc >> 16);
            packet[5] = (byte)(crc >> 24);
            Buffer.BlockCopy(fromMarker, 0, packet, 6, fromMarker.Length);
            return packet;
        }

        private static bool TryUnwrap(byte[] packet, out byte type, out byte[] payload)
        {
            type = 0;
            payload = null;
            if (packet == null || packet.Length < 8 || packet[0] != (byte)'B' || packet[1] != (byte)'E' || packet[6] != 0xFF)
            {
                return false;
            }

            uint stated = (uint)(packet[2] | (packet[3] << 8) | (packet[4] << 16) | (packet[5] << 24));
            uint actual = Crc(packet, 6, packet.Length - 6);
            if (stated != actual)
            {
                return false;
            }

            type = packet[7];
            payload = new byte[packet.Length - 8];
            if (payload.Length > 0)
            {
                Buffer.BlockCopy(packet, 8, payload, 0, payload.Length);
            }

            return true;
        }

        private static uint Crc(byte[] data)
        {
            return Crc(data, 0, data.Length);
        }

        private static uint Crc(byte[] data, int offset, int count)
        {
            uint crc = 0xFFFFFFFF;
            for (int i = 0; i < count; i++)
            {
                crc = CrcTable[(crc ^ data[offset + i]) & 0xFF] ^ (crc >> 8);
            }

            return ~crc;
        }

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                uint crc = i;
                for (int bit = 0; bit < 8; bit++)
                {
                    if ((crc & 1) != 0)
                    {
                        crc = (crc >> 1) ^ 0xEDB88320;
                    }
                    else
                    {
                        crc >>= 1;
                    }
                }

                table[i] = crc;
            }

            return table;
        }
    }
}
