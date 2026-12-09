using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using CommunityToolkit.Mvvm.ComponentModel;
using MediatR;
using TrayScanStandard.Attritubes;
using TrayScanStandard.Mediator.Commands;
using TrayScanStandard.View.CZPallet;
using TrayScanStandard.View.User;
using TrayScanStandard.ViewModel;

namespace TrayScanStandard.View
{
    /// <summary>
    /// SettingView.xaml 的交互逻辑
    /// </summary>
    [PowerView(PowerEnum.程序参数设定)]
    public partial class SettingView : Page
    {
        private sealed record SettingsSnapshot(
            string Port,
            int CameraCount,
            int LogDeleteDay,
            bool CameraEnable,
            bool IsAlgoEnable);

        private SettingsSnapshot? _savedSettings;

        public SettingViewModel ViewModel
        {
            get;
        }

        public SettingView()
        {
            DataContext = this;
            ViewModel = App.GetService<SettingViewModel>();
            InitializeComponent();
        }

        internal void ApplyPermissions(bool canConfigureProgram, bool canManageBattery)
        {
            var programSettingsVisibility = canConfigureProgram ? Visibility.Visible : Visibility.Collapsed;
            ProgramSettings.Visibility = programSettingsVisibility;
            LogAndAccessSettings.Visibility = programSettingsVisibility;
            FeatureSettings.Visibility = programSettingsVisibility;
            BatteryManagerButton.Visibility = canManageBattery ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            IPBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            CameraCountBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            LogDeleteDayBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();

            var currentSettings = CaptureSettings();
            MainStorage.SaveManager.Save();
            var changes = DescribeChanges(_savedSettings, currentSettings);
            if (changes.Count > 0)
            {
                await App.GetService<IMediator>().Send(
                    new OperationLogCommand($"修改系统参数：{string.Join("；", changes)}"));
            }
            _savedSettings = currentSettings;

            SaveButton.Content = "√ 保存成功";
            SaveButton.IsEnabled = false;
            await Task.Delay(1000);
            SaveButton.Content = "保存设定";

            SaveButton.IsEnabled = true;
        }

        private void SettingView_Loaded(object sender, RoutedEventArgs e)
        {
            _savedSettings = CaptureSettings();
        }

        private static SettingsSnapshot CaptureSettings()
        {
            var saves = MainStorage.Saves;
            return new SettingsSnapshot(
                saves.Port,
                saves.CameraCount,
                saves.LogDeleteDay,
                saves.CameraEnable,
                saves.IsAlgoEnable);
        }

        private static List<string> DescribeChanges(SettingsSnapshot? previous, SettingsSnapshot current)
        {
            if (previous is null)
            {
                return [];
            }

            var changes = new List<string>();
            AddChange(changes, "本地监听端口", previous.Port, current.Port);
            AddChange(changes, "相机个数", previous.CameraCount, current.CameraCount);
            AddChange(changes, "日志清理时间(天)", previous.LogDeleteDay, current.LogDeleteDay);
            AddChange(changes, "相机启用", previous.CameraEnable, current.CameraEnable);
            AddChange(changes, "算法启用", previous.IsAlgoEnable, current.IsAlgoEnable);
            return changes;
        }

        private static void AddChange<T>(ICollection<string> changes, string name, T previous, T current)
        {
            if (!EqualityComparer<T>.Default.Equals(previous, current))
            {
                changes.Add($"{name}：{previous} -> {current}");
            }
        }

        private void SetPower_Click(object sender, RoutedEventArgs e)
        {
            new PowerSettingWindows().ShowDialog();

        }

        private void BatteryManager_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.NageTo<BatteryManager>();
        }

        //private void StationSetting_Click(object sender, RoutedEventArgs e)
        //{
        //    App.GetService<StationSettingView>().ShowDialog();

        //}
    }
}
