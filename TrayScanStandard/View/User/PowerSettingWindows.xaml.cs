using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using MediatR;
//using Microsoft.IdentityModel.Logging;
using TrayScanStandard.Attritubes;
using TrayScanStandard.Mediator.Commands;
using XCZZJC2024.Utils;

namespace TrayScanStandard.View.User
{
    public partial class PowerSettingWindows : Window
    {
        public PowerSettingWindows()
        {
            InitializeComponent();
        }

        private static readonly RoleEnum[] VisibleRoles = Enum.GetValues<RoleEnum>().SkipLast(1).ToArray();

        private readonly Dictionary<PowerEnum, List<CheckBox>> _checkBoxesMap = [];
        private readonly Dictionary<(PowerEnum Power, RoleEnum Role), bool> _originalValues = [];
        private void PowerSettingWindows_OnLoaded(object sender, RoutedEventArgs e)
        {
            EnsurePowerTable();
            _checkBoxesMap.Clear();
            _originalValues.Clear();
            PowerPanel.Children.Clear();

            PowerPanel.Children.Add(new TextBlock
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 20, 0, 20),
                Text = Properties.Resources.PermissionsSetting,
                FontSize = 20
            });

            foreach (var power in Enum.GetValues<PowerEnum>())
            {
                if (typeof(PowerEnum).GetMember(power.ToString())[0].GetCustomAttribute<NotShowAttribute>() != null)
                {
                    continue;
                }

                _checkBoxesMap[power] = [];

                StackPanel container = new()
                {
                    HorizontalAlignment = HorizontalAlignment.Center
                };

                TextBlock powerText = new()
                {
                    Text = Utils.Utils.GetPowerName(power),
                    FontSize = 24,
                    Margin = new Thickness(0, 10, 0, 0)
                };

                StackPanel rolePanel = new()
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center
                };

                foreach (var role in VisibleRoles)
                {
                    var isAllowed = MainStorage.Saves.PowerTable[power].TryGetValue(role, out var savedValue)
                        && savedValue;
                    CheckBox checkBox = new()
                    {
                        IsChecked = isAllowed,
                        Content = Utils.Utils.GetRoleName(role),
                        Margin = new Thickness(8, 0, 8, 0)
                    };

                    _originalValues[(power, role)] = isAllowed;
                    _checkBoxesMap[power].Add(checkBox);
                    rolePanel.Children.Add(checkBox);
                }

                container.Children.Add(powerText);
                container.Children.Add(rolePanel);
                PowerPanel.Children.Add(container);
            }
        }

        private async void ButtonBase_OnClick(object sender, RoutedEventArgs e)
        {
            EnsurePowerTable();
            var changes = new List<string>();

            foreach (var keyValuePair in _checkBoxesMap)
            {
                for (var i = 0; i < keyValuePair.Value.Count; i++)
                {
                    var role = VisibleRoles[i];
                    var isAllowed = keyValuePair.Value[i].IsChecked ?? false;
                    var wasAllowed = _originalValues[(keyValuePair.Key, role)];
                    if (wasAllowed != isAllowed)
                    {
                        changes.Add($"{Utils.Utils.GetPowerName(keyValuePair.Key)} / {Utils.Utils.GetRoleName(role)}："
                            + $"{(wasAllowed ? "允许" : "禁止")} -> {(isAllowed ? "允许" : "禁止")}");
                    }

                    MainStorage.Saves.PowerTable[keyValuePair.Key][role] = isAllowed;
                }
            }

            MainStorage.SaveManager.Save();
            if (changes.Count > 0)
            {
                await App.GetService<IMediator>().Send(
                    new OperationLogCommand($"修改权限配置：{string.Join("；", changes)}"));
            }
            Close();
        }

        private static void EnsurePowerTable()
        {
            foreach (var power in Enum.GetValues<PowerEnum>())
            {
                if (!MainStorage.Saves.PowerTable.ContainsKey(power))
                {
                    MainStorage.Saves.PowerTable[power] = [];
                }

                foreach (var role in Enum.GetValues<RoleEnum>())
                {
                    if (!MainStorage.Saves.PowerTable[power].ContainsKey(role))
                    {
                        MainStorage.Saves.PowerTable[power][role] = false;
                    }
                }
            }
        }
    }
}
