using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using TrayScanStandard.Models;

namespace TrayScanStandard.ViewModel
{
    public partial class SettingViewModel(MainViewModel mainViewModel) : ObservableRecipient
    {
        public WcsSaves Saves => MainStorage.Saves;
        public Apis.Plc.PlcSettingsEditor Plc { get; } = new(MainStorage.Saves.PlcSettings);

        public sealed record TriggerModeOption(CommunicationMode Value, string Name);
        public IReadOnlyList<TriggerModeOption> TriggerModes { get; } =
        [new(CommunicationMode.Wcs, "wcs触发"), new(CommunicationMode.Plc, "plc触发")];

        private CommunicationMode _selectedCommunicationMode = MainStorage.Saves.CommunicationMode;

        // Explicit properties are also visible to the XAML designer before generators run.
        public CommunicationMode SelectedCommunicationMode
        {
            get => _selectedCommunicationMode;
            set
            {
                if (SetProperty(ref _selectedCommunicationMode, value))
                {
                    OnPropertyChanged(nameof(IsWcsTrigger));
                    OnPropertyChanged(nameof(IsPlcTrigger));
                }
            }
        }

        private string _httpListenPort = MainStorage.Saves.Port;

        public string HttpListenPort
        {
            get => _httpListenPort;
            set => SetProperty(ref _httpListenPort, value);
        }

        public bool IsWcsTrigger => SelectedCommunicationMode == CommunicationMode.Wcs;
        public bool IsPlcTrigger => !IsWcsTrigger;

        public void SaveCommunicationSettings()
        {
            CommitCommunicationSettings(BuildCommunicationSettings());
        }

        public CommunicationSettings BuildCommunicationSettings() => CommunicationSettings.Create(SelectedCommunicationMode, HttpListenPort,
            IsPlcTrigger ? Plc.Build() : Saves.PlcSettings);

        public void CommitCommunicationSettings(CommunicationSettings settings)
        {
            Saves.CommunicationMode = settings.Mode;
            Saves.Port = settings.HttpPort.ToString();
            Saves.PlcSettings = settings.Plc;
        }

        [ObservableProperty]
        bool _canEditing = true;
        public bool IsBackGround
        {
            get => Saves.BackGroundEnable == System.Windows.Visibility.Visible;
            set
            {
                Saves.BackGroundEnable = value ? System.Windows.Visibility.Visible : System.Windows.Visibility.Hidden;
                mainViewModel.HasBackGround = Saves.BackGroundEnable;
            }
        }

    }
}
