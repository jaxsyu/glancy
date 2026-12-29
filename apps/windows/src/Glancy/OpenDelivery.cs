using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Glancy.Files;
using Microsoft.Win32.SafeHandles;

namespace Glancy;

internal enum DeliveryStatus { Listening, Delivered, Busy }

internal sealed class OpenDelivery : IDisposable
{
    private const PipeOptions Options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
    private readonly CancellationTokenSource _stop = new();
    private readonly string _name;
    private NamedPipeServerStream? _listener;

    internal OpenDelivery()
    {
        using var user = WindowsIdentity.GetCurrent();
        using var self = Process.GetCurrentProcess();
        var admin = new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator);
        var image = Environment.ProcessPath?.ToUpperInvariant() ?? "";
        var install = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(image)).AsSpan(0, 16));
        _name = $"Glancy.Open.2.{self.SessionId}.{user.User?.Value}.{admin}.{install}";
    }

    internal async Task<DeliveryStatus> Start(string[] paths, Func<LaunchBatch, CancellationToken, Task> deliver)
    {
        // Creating the first pipe is the election. A closing owner may
        // disappear before Connect, so retry the election after a broken pipe.
        for (var attempt = 0; attempt < 3; ++attempt)
        {
            try
            {
                _listener = new NamedPipeServerStream(_name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    Options | PipeOptions.FirstPipeInstance);
                _ = Listen(_listener, deliver, _stop.Token);
                return DeliveryStatus.Listening;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

            var sent = false;
            try
            {
                using var client = new NamedPipeClientStream(".", _name, PipeDirection.InOut, Options,
                    TokenImpersonationLevel.Identification);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                await client.ConnectAsync(700, timeout.Token);
                if (!GetNamedPipeServerProcessId(client.SafePipeHandle, out var id) || !SameProgram(id))
                    return DeliveryStatus.Busy;
                if (id != Environment.ProcessId)
                    AllowSetForegroundWindow(id);
                await client.WriteAsync(LaunchBatch.Create(paths).Encode(), timeout.Token);
                sent = true;
                var ack = new byte[1];
                await client.ReadExactlyAsync(ack, timeout.Token);
                if (ack[0] != 1)
                    return DeliveryStatus.Busy;
                return DeliveryStatus.Delivered;
            }
            catch (Exception e) when (e is IOException or TimeoutException)
            {
                if (sent)
                    return DeliveryStatus.Busy;
            }
            catch (Exception e) when (e is UnauthorizedAccessException or OperationCanceledException
                or InvalidDataException or ArgumentException)
            {
                return DeliveryStatus.Busy;
            }
        }
        return DeliveryStatus.Busy;
    }

    private static bool SameProgram(int id)
    {
        try
        {
            using var peer = Process.GetProcessById(id);
            using var self = Process.GetCurrentProcess();
            return self.SessionId == peer.SessionId && Environment.ProcessPath is { } path &&
                DocumentPaths.Comparer.Equals(peer.MainModule?.FileName, path);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception
            or NotSupportedException) { return false; }
    }

    private static async Task Listen(NamedPipeServerStream pipe, Func<LaunchBatch, CancellationToken, Task> deliver, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var id) || !SameProgram(id))
                    continue;
                var paths = await LaunchBatch.Read(pipe, timeout.Token).ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();
                await deliver(paths, timeout.Token).ConfigureAwait(false);
                await pipe.WriteAsync(new byte[] { 1 }, timeout.Token).ConfigureAwait(false);
                // Disconnect discards unread bytes. Wait for the sender to
                // consume the acknowledgement and close its half first.
                await pipe.ReadAsync(new byte[1], timeout.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException
                or OperationCanceledException or ObjectDisposedException or UnauthorizedAccessException) { }
            finally
            {
                try
                {
                    if (!stop.IsCancellationRequested)
                        pipe.Disconnect();
                }
                catch (Exception e) when (e is IOException or InvalidOperationException) { }
            }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener?.Dispose();
        _stop.Dispose();
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int id);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int id);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool AllowSetForegroundWindow(int id);
}
