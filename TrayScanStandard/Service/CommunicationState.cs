using CommunityToolkit.Mvvm.ComponentModel;
using System.Windows;
using System.Windows.Media;
using TrayScanStandard.Models;

namespace TrayScanStandard.Service;

public sealed partial class CommunicationState : ObservableObject
{
    public CommunicationState(CommunicationMode mode) => IsPlcMode = mode == CommunicationMode.Plc;
    public bool IsPlcMode { get; }
    public bool IsHttpMode => !IsPlcMode;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PlcText)), NotifyPropertyChangedFor(nameof(PlcBrush))]
    private bool _plcConnected;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(WcsText)), NotifyPropertyChangedFor(nameof(WcsBrush))]
    private bool _wcsConnected;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HttpText)), NotifyPropertyChangedFor(nameof(HttpBrush))]
    private bool _httpListening;
    public string PlcText => PlcConnected ? "正常" : "停止";
    public string WcsText => WcsConnected ? "正常" : "停止";
    public string HttpText => HttpListening ? "正常" : "停止";
    public Brush PlcBrush => PlcConnected ? Brushes.Green : Brushes.Red;
    public Brush WcsBrush => WcsConnected ? Brushes.Green : Brushes.Red;
    public Brush HttpBrush => HttpListening ? Brushes.Green : Brushes.Red;

    public void SetPlc(bool connected) => Update(() => PlcConnected = connected);
    public void SetWcs(bool connected) => Update(() => WcsConnected = connected);
    public void SetHttp(bool listening) => Update(() => HttpListening = listening);
    private static void Update(Action update)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) update();
        else if (!dispatcher.HasShutdownStarted) dispatcher.BeginInvoke(update);
    }
}
