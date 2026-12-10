using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TrayScanStandard.Apis.Plc;
using TrayScanStandard.Apis.Wcs;
using TrayScanStandard.Models;

namespace TrayScanStandard.Service;

/// <summary>Mode is fixed for this run; idle communication parameters can be replaced on save.</summary>
public sealed class CommunicationRuntime(CommunicationSettings initial, HttpListenerSettings http,
    CommunicationState state, IServiceScopeFactory scopes, ILoggerFactory loggers,
    IWcsNetworkRouteResolver? routes = null) : IHostedService
{
    private readonly SemaphoreSlim _changes = new(1, 1);
    private Session? _session;
    private bool _stopped;
    public CommunicationSettings Current { get; private set; } = initial;
    public bool IsBusy => _session?.Plc.IsBusy == true;
    public Task StartAsync(CancellationToken token)
    {
        if (Current.Mode == CommunicationMode.Plc) _session = CreateSession(Current.Plc, false);
        return _session?.StartAsync(token) ?? Task.CompletedTask;
    }

    public async Task ApplyAsync(CommunicationSettings saved, CancellationToken token = default)
    {
        await _changes.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_stopped) throw new InvalidOperationException("程序正在退出，不能保存通信参数。");
            // A pending dropdown change never starts the other protocol before restart.
            var target = CommunicationSettings.Create(Current.Mode, saved.HttpPort.ToString(), saved.Plc);
            using var httpPause = target.HttpPort != Current.HttpPort ? WcsController.TryPauseForSettings() : null;
            if (target.HttpPort != Current.HttpPort && httpPause is null)
                throw new InvalidOperationException("HTTP拍照任务执行中，请在本盘完成后修改监听端口。");
            var replace = _session != null && target.Plc != Current.Plc;
            if (replace) await _session!.Plc.PauseForSettingsAsync(token).ConfigureAwait(false);
            try
            {
                if (target.HttpPort != Current.HttpPort)
                {
                    state.SetHttp(false);
                    try { await http.ApplyAsync(target.HttpPort, token).ConfigureAwait(false); }
                    finally { state.SetHttp(http.IsListening); }
                }
            }
            catch { if (replace) _session!.Plc.Resume(); throw; }
            if (replace)
            {
                var handled = SameTrigger(Current.Plc, target.Plc) && _session!.Plc.HandledHigh;
                await _session!.StopAsync(token).ConfigureAwait(false);
                _session = CreateSession(target.Plc, handled);
                await _session.StartAsync(token).ConfigureAwait(false);
            }
            Current = target;
            MainStorage.UpdateCommunicationParameters(target);
        }
        finally { _changes.Release(); }
    }

    private static bool SameTrigger(PlcSettings before, PlcSettings after) => before.PlcIp == after.PlcIp &&
        before.ModbusPort == after.ModbusPort &&
        before.TriggerAddress == after.TriggerAddress && before.TriggerValue == after.TriggerValue;

    private Session CreateSession(PlcSettings settings, bool handled)
    {
        var socket = new WcsSocketClient(settings, loggers.CreateLogger<WcsSocketClient>(), routes);
        var processor = new PlcCaptureProcessor(scopes, loggers.CreateLogger<PlcCaptureProcessor>());
        var plc = new PlcCommunicationService(settings, new ModbusTcpClient(settings), socket, processor,
            loggers.CreateLogger<PlcCaptureWorkflow>(), loggers.CreateLogger<PlcCommunicationService>()) { HandledHigh = handled };
        return new Session(plc, socket, state);
    }

    public async Task StopAsync(CancellationToken token)
    {
        await _changes.WaitAsync(token).ConfigureAwait(false);
        try
        {
            _stopped = true;
            if (_session != null) await _session.StopAsync(token).ConfigureAwait(false);
            _session = null;
        }
        finally
        {
            state.SetPlc(false); state.SetWcs(false); state.SetHttp(false);
            _changes.Release();
        }
    }

    private sealed class Session(PlcCommunicationService plc, WcsSocketClient socket, CommunicationState state)
    {
        public PlcCommunicationService Plc => plc;
        public async Task StartAsync(CancellationToken token)
        {
            state.SetPlc(false); state.SetWcs(false);
            plc.ConnectionChanged += state.SetPlc;
            socket.ConnectionChanged += state.SetWcs;
            await socket.StartAsync(token).ConfigureAwait(false);
            await plc.StartAsync(token).ConfigureAwait(false);
        }
        public async Task StopAsync(CancellationToken token)
        {
            // Cancel both at once, so a blocked capture cannot prevent closing the Socket.
            try { await Task.WhenAll(plc.StopAsync(token), socket.StopAsync(token)).ConfigureAwait(false); }
            finally
            {
                plc.ConnectionChanged -= state.SetPlc;
                socket.ConnectionChanged -= state.SetWcs;
                plc.Dispose(); socket.Dispose();
                state.SetPlc(false); state.SetWcs(false);
            }
        }
    }
}
