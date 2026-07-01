using System.IO.Pipes;
using System.Net.Sockets;
using PandaWOW.Launcher.Diagnostics;

namespace PandaWOW.Launcher.Services;

public sealed class SingleInstanceService : IDisposable
{
    private const string MutexName = "PandaWOW.Launcher.SingleInstance";
    private const string PipeName = "PandaWOW.Launcher.Activation";

    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _cancellation = new();
    private Action? _activationHandler;
    private bool _activationPending;
    private bool _ownsMutex;

    private SingleInstanceService(Mutex mutex, bool ownsMutex)
    {
        _mutex = mutex;
        _ownsMutex = ownsMutex;
    }

    public static SingleInstanceService Acquire(out bool isPrimary)
    {
        var mutex = new Mutex(true, MutexName, out isPrimary);
        return new SingleInstanceService(mutex, isPrimary);
    }

    public void StartListening()
    {
        if (!_ownsMutex)
        {
            return;
        }

        _ = ListenAsync(_cancellation.Token);
    }

    public void SetActivationHandler(Action activationHandler)
    {
        _activationHandler = activationHandler;
        if (!_activationPending)
        {
            return;
        }

        _activationPending = false;
        activationHandler();
    }

    public static void SignalPrimaryInstance()
    {
        try
        {
            using var client = new NamedPipeClientStream(
                ".",
                PipeName,
                PipeDirection.Out,
                PipeOptions.Asynchronous);
            client.Connect(1200);
            client.WriteByte(1);
            client.Flush();
        }
        catch (Exception error)
        {
            LauncherLog.Warning(
                "SingleInstance",
                $"Could not signal the primary instance: {error.Message}");
        }
    }

    public void Dispose()
    {
        _cancellation.Cancel();
        _cancellation.Dispose();
        if (_ownsMutex)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }
            _ownsMutex = false;
        }
        _mutex.Dispose();
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.In,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(cancellationToken);
                var signal = new byte[1];
                _ = await server.ReadAsync(signal, cancellationToken);
                var handler = _activationHandler;
                if (handler is null)
                {
                    _activationPending = true;
                }
                else
                {
                    handler();
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error) when (
                error is UnauthorizedAccessException or SocketException)
            {
                LauncherLog.Warning(
                    "SingleInstance",
                    $"Activation channel is unavailable: {error.Message}");
                return;
            }
            catch (Exception error)
            {
                LauncherLog.Error(
                    "SingleInstance",
                    "Activation listener failed.",
                    error);
                await Task.Delay(250, cancellationToken);
            }
        }
    }
}
