using System.IO;
using System.IO.Pipes;
using System.Text;

namespace YetAnotherTaskDrawer.Services;

public sealed class IpcService : IDisposable
{
    public const string PipeName = "YetAnotherTaskDrawer_IPC_v1";

    private CancellationTokenSource? _cts;
    private Task? _listenTask;

    public event Action<string>? MessageReceived;

    public void StartServer()
    {
        _cts = new CancellationTokenSource();
        _listenTask = Task.Run(() => ListenLoopAsync(_cts.Token));
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.In,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);

                using var reader = new StreamReader(server, Encoding.UTF8);
                var message = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(message))
                {
                    MessageReceived?.Invoke(message.Trim());
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // Brief pause before retrying pipe server
                try { await Task.Delay(100, ct).ConfigureAwait(false); } catch { break; }
            }
        }
    }

    public static bool SendMessage(string message, int timeoutMs = 1000)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(timeoutMs);
            using var writer = new StreamWriter(client, Encoding.UTF8) { AutoFlush = true };
            writer.WriteLine(message);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
    }
}
