using System.IO.Pipes;
using System.Text.Json;
using WindowsTabber.Core;

namespace WindowsTabber.Platform;

/// <summary>
/// Same-user local named-pipe client used by WindowsTabber.Settings and tests.
/// Connects strictly to "." (local machine) with CurrentUserOnly enabled.
/// </summary>
public sealed class AgentIpcClient(string pipeName)
{
    public string PipeName => pipeName;

    public async Task<IpcResponse> SendAsync(IpcRequest request, int timeoutMs = 2000, CancellationToken ct = default)
    {
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(Math.Max(100, timeoutMs));

        try
        {
            await using NamedPipeClientStream client = new(
                ".",
                pipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

            await client.ConnectAsync(linked.Token).ConfigureAwait(false);
            byte[] payload = JsonSerializer.SerializeToUtf8Bytes(request, IpcJsonContext.Default.IpcRequest);
            await AgentIpcProtocol.WriteFrameAsync(client, payload, linked.Token).ConfigureAwait(false);

            byte[]? reply = await AgentIpcProtocol.ReadFrameAsync(client, linked.Token).ConfigureAwait(false);
            if (reply is null)
            {
                return new IpcResponse(false, "Agent closed the pipe before replying.");
            }

            IpcResponse? response = JsonSerializer.Deserialize(reply, IpcJsonContext.Default.IpcResponse);
            return response ?? new IpcResponse(false, "Received an invalid response from the agent.");
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException or JsonException)
        {
            return new IpcResponse(false, ex.Message);
        }
    }
}
