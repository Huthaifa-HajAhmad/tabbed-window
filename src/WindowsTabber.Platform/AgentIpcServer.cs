using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using WindowsTabber.Core;

namespace WindowsTabber.Platform;

/// <summary>
/// Same-user local named-pipe server created via CreateNamedPipeW with an explicit user-SID
/// SDDL ACL, Medium Mandatory Integrity Label, and PIPE_REJECT_REMOTE_CLIENTS so only the
/// signed-in user on this machine at Medium integrity or higher can connect. Native AOT safe.
/// </summary>
public sealed class AgentIpcServer : IDisposable
{
    private const uint PipeAccessDuplex = 0x00000003;
    private const uint FileFlagFirstPipeInstance = 0x00080000;
    private const uint FileFlagOverlapped = 0x40000000;
    private const uint PipeTypeByte = 0x00000000;
    private const uint PipeReadModeByte = 0x00000000;
    private const uint PipeRejectRemoteClients = 0x00000008;
    private const uint PipeUnlimitedInstances = 255;
    private const uint SddlRevision1 = 1;
    private const int ClientTimeoutMs = 5000;

    private readonly string _pipeName;
    private readonly Func<IpcRequest, CancellationToken, Task<IpcResponse>> _handler;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _clientSlots = new(4, 4);
    private readonly ConcurrentDictionary<int, Task> _activeClients = new();
    private readonly Task _loopTask;
    private int _nextClientId;
    private int _disposed;

    public string PipeName => _pipeName;

    public AgentIpcServer(string pipeName, Func<IpcRequest, CancellationToken, Task<IpcResponse>> handler)
    {
        if (string.IsNullOrWhiteSpace(pipeName) || pipeName.Contains('\\') || pipeName.Contains('/'))
        {
            throw new ArgumentException("Pipe name must be a non-empty local segment without path separators.", nameof(pipeName));
        }

        _pipeName = pipeName;
        _handler = handler;
        _loopTask = Task.Run(() => RunAcceptLoopAsync(_cts.Token));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) { return; }
        _cts.Cancel();
        try
        {
            Task[] waitList = [_loopTask, .. _activeClients.Values];
            _ = Task.WaitAll(waitList, TimeSpan.FromMilliseconds(500));
        }
        catch (AggregateException) { }
        if (_activeClients.IsEmpty && _loopTask.IsCompleted)
        {
            _cts.Dispose();
            _clientSlots.Dispose();
        }
    }

    private async Task RunAcceptLoopAsync(CancellationToken ct)
    {
        bool firstInstance = true;
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            bool slotAcquired = false;
            try
            {
                await _clientSlots.WaitAsync(ct).ConfigureAwait(false);
                slotAcquired = true;
                server = CreateSecureServerStream(_pipeName, firstInstance);
                firstInstance = false;
                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                NamedPipeServerStream connected = server;
                server = null;
                int id = Interlocked.Increment(ref _nextClientId);
                Task clientTask = Task.Run(() => ServeConnectedClientAsync(id, connected, ct), CancellationToken.None);
                _activeClients[id] = clientTask;
                slotAcquired = false;
            }
            catch (OperationCanceledException)
            {
                server?.Dispose();
                if (slotAcquired) { _clientSlots.Release(); }
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                server?.Dispose();
                if (slotAcquired) { _clientSlots.Release(); }
                try { await Task.Delay(50, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private async Task ServeConnectedClientAsync(int id, NamedPipeServerStream stream, CancellationToken serverCt)
    {
        try
        {
            using CancellationTokenSource clientCts = CancellationTokenSource.CreateLinkedTokenSource(serverCt);
            clientCts.CancelAfter(ClientTimeoutMs);
            await HandleClientAsync(stream, clientCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            // Transient disconnect, timeout, or invalid frame; keep accepting future clients.
        }
        finally
        {
            stream.Dispose();
            _activeClients.TryRemove(id, out _);
            if (Volatile.Read(ref _disposed) == 0)
            {
                try { _clientSlots.Release(); }
                catch (ObjectDisposedException) { }
            }
        }
    }

    private async Task HandleClientAsync(NamedPipeServerStream stream, CancellationToken ct)
    {
        byte[]? frame = await AgentIpcProtocol.ReadFrameAsync(stream, ct).ConfigureAwait(false);
        if (frame is null) { return; }

        IpcResponse response;
        try
        {
            IpcRequest? request = JsonSerializer.Deserialize(frame, IpcJsonContext.Default.IpcRequest);
            response = request is null || string.IsNullOrWhiteSpace(request.Action)
                ? new IpcResponse(false, "Malformed IPC request.")
                : await _handler(request, ct).ConfigureAwait(false);
        }
        catch (JsonException) { response = new IpcResponse(false, "Invalid JSON payload."); }

        byte[] reply = JsonSerializer.SerializeToUtf8Bytes(response, IpcJsonContext.Default.IpcResponse);
        await AgentIpcProtocol.WriteFrameAsync(stream, reply, ct).ConfigureAwait(false);
    }

    private static NamedPipeServerStream CreateSecureServerStream(string pipeName, bool firstInstance)
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        string userSid = identity.User?.Value
            ?? throw new InvalidOperationException("Could not determine current Windows user SID.");
        // Allow full access strictly to this user SID and block low-integrity sandboxed processes.
        string sddl = $"D:(A;;GA;;;{userSid})S:(ML;;NW;;;ME)";
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl, SddlRevision1, out nint securityDescriptor, out _))
        {
            throw new InvalidOperationException($"Failed to build pipe security descriptor (Win32 error {Marshal.GetLastWin32Error()}).");
        }

        try
        {
            SecurityAttributes sa = new()
            {
                Length = (uint)Marshal.SizeOf<SecurityAttributes>(),
                SecurityDescriptor = securityDescriptor,
                InheritHandle = 0
            };
            uint openMode = PipeAccessDuplex | FileFlagOverlapped | (firstInstance ? FileFlagFirstPipeInstance : 0u);
            nint rawHandle = CreateNamedPipeW(
                $@"\\.\pipe\{pipeName}", openMode,
                PipeTypeByte | PipeReadModeByte | PipeRejectRemoteClients,
                PipeUnlimitedInstances, 65_536, 65_536, 0, ref sa);

            SafePipeHandle handle = new(rawHandle, ownsHandle: true);
            if (handle.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new IOException($"CreateNamedPipeW failed with Win32 error {err}.");
            }

            return new NamedPipeServerStream(PipeDirection.InOut, isAsync: true, isConnected: false, handle);
        }
        finally { if (securityDescriptor != 0) { _ = LocalFree(securityDescriptor); } }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes { public uint Length; public nint SecurityDescriptor; public int InheritHandle; }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateNamedPipeW(string lpName, uint dwOpenMode, uint dwPipeMode, uint nMaxInstances, uint nOutBufferSize, uint nInBufferSize, uint nDefaultTimeOut, ref SecurityAttributes lpSecurityAttributes);

    [DllImport("advapi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string stringSecurityDescriptor, uint stringSdRevision, out nint securityDescriptor, out uint securityDescriptorSize);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint LocalFree(nint hMem);
}
