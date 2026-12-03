using System.IO.Pipes;
using System.Net.Sockets;
using System.Text;

namespace CouchSwitch.Services;

public sealed class SingleInstanceIpc : IDisposable
{
    private const string WindowsPipeName = "CouchSwitch_IPC_v2";
    private readonly CancellationTokenSource _cts = new();
    private Socket? _unixListener;
    private string? _unixSocketPath;

    public static string GetUnixSocketPath()
    {
        string? runtimeDir = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        if (!string.IsNullOrWhiteSpace(runtimeDir) && Directory.Exists(runtimeDir))
            return Path.Combine(runtimeDir, "couchswitch.sock");

        string user = Environment.UserName;
        return Path.Combine(Path.GetTempPath(), $"couchswitch-{user}.sock");
    }

    public static async Task<(bool Connected, string Response)> TrySendCommandAsync(string command, int timeoutMs = 1500)
    {
        if (OperatingSystem.IsLinux())
        {
            string sockPath = GetUnixSocketPath();
            if (!File.Exists(sockPath)) return (false, "");

            try
            {
                using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                using var cts = new CancellationTokenSource(timeoutMs);
                await socket.ConnectAsync(new UnixDomainSocketEndPoint(sockPath), cts.Token);
                using var stream = new NetworkStream(socket, ownsSocket: false);
                using var writer = new StreamWriter(stream, Encoding.UTF8, leaveOpen: true) { AutoFlush = true };
                using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);

                await writer.WriteLineAsync(command);
                string? reply = await reader.ReadLineAsync(cts.Token);
                return (true, reply ?? "OK");
            }
            catch
            {
                return (false, "");
            }
        }
        else
        {
            try
            {
                using var client = new NamedPipeClientStream(".", WindowsPipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                await client.ConnectAsync(timeoutMs);
                using var writer = new StreamWriter(client, Encoding.UTF8, leaveOpen: true) { AutoFlush = true };
                using var reader = new StreamReader(client, Encoding.UTF8, leaveOpen: true);

                await writer.WriteLineAsync(command);
                string? reply = await reader.ReadLineAsync();
                return (true, reply ?? "OK");
            }
            catch
            {
                return (false, "");
            }
        }
    }

    public void StartServer(Func<string, Task<string>> handler)
    {
        if (OperatingSystem.IsLinux())
        {
            _unixSocketPath = GetUnixSocketPath();
            try
            {
                if (File.Exists(_unixSocketPath))
                    File.Delete(_unixSocketPath);
            }
            catch { }

            _unixListener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            _unixListener.Bind(new UnixDomainSocketEndPoint(_unixSocketPath));
            _unixListener.Listen(8);

            _ = Task.Run(() => UnixAcceptLoopAsync(handler, _cts.Token));
        }
        else
        {
            _ = Task.Run(() => WindowsPipeLoopAsync(handler, _cts.Token));
        }
    }

    private async Task UnixAcceptLoopAsync(Func<string, Task<string>> handler, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _unixListener != null)
        {
            try
            {
                using var client = await _unixListener.AcceptAsync(ct);
                using var stream = new NetworkStream(client, ownsSocket: false);
                using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
                using var writer = new StreamWriter(stream, Encoding.UTF8, leaveOpen: true) { AutoFlush = true };

                string? cmd = await reader.ReadLineAsync(ct);
                if (!string.IsNullOrWhiteSpace(cmd))
                {
                    string reply = await handler(cmd.Trim());
                    await writer.WriteLineAsync(reply);
                }
            }
            catch (OperationCanceledException) { break; }
            catch { }
        }
    }

    private async Task WindowsPipeLoopAsync(Func<string, Task<string>> handler, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(WindowsPipeName, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(ct);

                using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
                using var writer = new StreamWriter(server, Encoding.UTF8, leaveOpen: true) { AutoFlush = true };

                string? cmd = await reader.ReadLineAsync(ct);
                if (!string.IsNullOrWhiteSpace(cmd))
                {
                    string reply = await handler(cmd.Trim());
                    await writer.WriteLineAsync(reply);
                }
            }
            catch (OperationCanceledException) { break; }
            catch { await Task.Delay(250, ct); }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _unixListener?.Close(); } catch { }
        try { _unixListener?.Dispose(); } catch { }
        if (!string.IsNullOrWhiteSpace(_unixSocketPath))
        {
            try
            {
                if (File.Exists(_unixSocketPath))
                    File.Delete(_unixSocketPath);
            }
            catch { }
        }
        _cts.Dispose();
    }
}
