using System;
using LanguageExt.Pipes;
using LinxUniverse.DI;
using MediatR;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using TrayScanStandard.Attritubes;
using TrayScanStandard.Mediator.Queries;
using TrayScanStandard.View;
using TrayScanStandard.View.CZPallet;
using TrayScanStandard.Utils;
using TrayScanStandard.ViewModel;
using VMWebAIClient;

namespace TrayScanStandard
{
    /// <summary>
    /// 主窗口的交互逻辑。XAML
    /// </summary>
    public partial class MainWindow : Window
    {
        public MainViewModel ViewModel
        {
            get; set;
        }
        public IVMWebAIClient VMClient { get; }

        public MainWindow()
        {
            // 读盘恢复配置，没有文件就用默认配置
            MainStorage.SaveManager.Load();
            ThemeService.Apply(MainStorage.Saves.Theme);
            MainStorage.Saves.Theme = ThemeService.CurrentTheme;
            ChangeLanguage();
            DataContext = this;
            ViewModel = App.GetService<MainViewModel>();
            VMClient = App.GetService<IVMWebAIClient>();
            InitializeComponent();
            UpdateThemeButton();
        }

        private void ThemeToggleButton_Click(object sender, RoutedEventArgs e)
        {
            ThemeService.Apply(ThemeService.GetNextTheme());
            MainStorage.Saves.Theme = ThemeService.CurrentTheme;
            MainStorage.SaveManager.Save();
            UpdateThemeButton();
        }

        private void UpdateThemeButton()
        {
            if (ThemeToggleButton == null)
            {
                return;
            }

            ThemeToggleIcon.Text = ThemeService.CurrentTheme == ThemeService.LightBlue
                ? "\uE708"
                : "\uE706";
            ThemeToggleButton.ToolTip =
                $"切换主题（当前：{ThemeService.GetDisplayName(ThemeService.CurrentTheme)}）";
        }

        private bool _isSidebarCollapsed;

        private void SidebarToggleButton_Click(object sender, RoutedEventArgs e)
        {
            _isSidebarCollapsed = !_isSidebarCollapsed;
            ApplySidebarVisualState(_isSidebarCollapsed);
        }

        private void ApplySidebarVisualState(bool collapsed)
        {
            NavigationColumn.Width = new GridLength(collapsed ? 64 : 220);
            ApplicationTitle.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
            NavigationTitle.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
            NavigationStack.Margin = collapsed
                ? new Thickness(5, 42, 5, 58)
                : new Thickness(10, 42, 10, 58);

            foreach (var menuItem in new[]
                     {
                         ScanDisplayBtn,
                         CameraList,
                         LightBtn,
                         ZPALgo,
                         LogDash,
                         OperationLogBtn,
                         Setting
                     })
            {
                menuItem.HorizontalContentAlignment = collapsed
                    ? HorizontalAlignment.Center
                    : HorizontalAlignment.Stretch;
            }

            SidebarToggleGlyph.Text = collapsed ? "\uE76C" : "\uE76B";
            SidebarToggleLabel.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
            SidebarToggleButton.ToolTip = collapsed ? "展开导航" : "收起导航";
        }

        private static void ChangeLanguage()
        {
            switch (MainStorage.Saves.Lang)
            {
                case 0:
                    Properties.Resources.Culture = new System.Globalization.CultureInfo("zh-CN");
                    break;
                case 1:
                    Properties.Resources.Culture = new System.Globalization.CultureInfo("en-US");
                    break;
                case 2:
                    Properties.Resources.Culture = new System.Globalization.CultureInfo("hu");
                    break;
                default:
                    break;
            }
        }

        //public static void NageTo<T>() where T : FrameworkElement
        //{
        //    (App.Current.MainWindow as MainWindow)!.ContentFrame.Content = App.GetService<T>();
        //}

        /// <summary>
        /// 导航到指定页面
        /// </summary>
        /// <param name="frameworkElement"></param>
        public static async void NageTo(FrameworkElement frameworkElement)
        {
            var mediator1 = App.GetService<IMediator>();
            var mainWindow = (App.Current.MainWindow as MainWindow)!;

            var tt = frameworkElement.GetType().GetCustomAttribute<PowerViewAttribute>();
            if (tt != null)
            {
                if (await mediator1.Send(new CheckPowerQuery(tt.Power)))
                {

                }
                else
                {
                    MessageBox.Show("当前没有权限访问此页面!");
                    DisposeCurrentContent(mainWindow);
                    mainWindow.ContentFrame.Content = null;
                    return;
                }
            }

            // 删除先前的内容以防止内存泄漏
            DisposeCurrentContent(mainWindow);
            mainWindow.ContentFrame.Content = frameworkElement;
        }

        public static async void NageTo<T>() where T : FrameworkElement
        {
            var mediator1 = App.GetService<IMediator>();
            var mainWindow = (App.Current.MainWindow as MainWindow)!;

            var tt = typeof(T).GetCustomAttribute<PowerViewAttribute>();
            if (tt != null)
            {
                if (await mediator1.Send(new CheckPowerQuery(tt.Power)))
                {

                }
                else
                {
                    MessageBox.Show("当前没有权限访问此页面!");
                    DisposeCurrentContent(mainWindow);
                    mainWindow.ContentFrame.Content = null;
                    return;
                }
            }
            
            if (mainWindow.ContentFrame.Content is not T)
            {
                // 删除先前的内容以防止内存泄漏
                DisposeCurrentContent(mainWindow);
                mainWindow.ContentFrame.Content = App.GetService<T>();
            }
        }

        /// <summary>
        /// 辅助方法，用于正确处理当前内容以防止内存泄漏
        /// </summary>
        /// <param name="mainWindow">主窗口实例</param>
        private static void DisposeCurrentContent(MainWindow mainWindow)
        {
            if (mainWindow.ContentFrame.Content is IDisposable disposableContent)
            {
                disposableContent.Dispose();
            }
            else if (mainWindow.ContentFrame.Content is FrameworkElement element)
            {
                // 为非一次性元素清除数据上下文和绑定
                BindingOperations.ClearAllBindings(element);
                element.DataContext = null;
            }
        }

        /// <summary>
        /// 电芯条码显示
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void RadioButton_Click(object sender, RoutedEventArgs e)
        {
            NageTo<ImageDisplayView>();
        }

        /// <summary>
        /// 相机管理界面
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void CameraList_Click(object sender, RoutedEventArgs e)
        {
            NageTo<AllBcrListView>();
        }

        /// <summary>
        /// 光源管理界面
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void LightBtn_Click(object sender, RoutedEventArgs e)
        {
            NageTo<LightManagerView>();
        }

        /// <summary>
        /// 扫码日志
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ZPALgo_Click(object sender, RoutedEventArgs e)
        {
            NageTo<PalletLogView>();
        }

        /// <summary>
        /// 日志窗口
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void LogDash_Click(object sender, RoutedEventArgs e)
        {
            NageTo<LogDashBoardView>();
        }

        /// <summary>
        /// 操作日志
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void OperationLog_Click(object sender, RoutedEventArgs e)
        {
            NageTo<OperationLogView>();
        }

        /// <summary>
        /// 程序参数设定
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private async void Setting_Click(object sender, RoutedEventArgs e)
        {
            var mediator = App.GetService<IMediator>();
            var canConfigureProgram = await mediator.Send(new CheckPowerQuery(PowerEnum.程序参数设定));
            var canManageBattery = await mediator.Send(new CheckPowerQuery(PowerEnum.电芯种类管理));
            if (!canConfigureProgram && !canManageBattery)
            {
                MessageBox.Show("当前没有权限访问此页面!");
                DisposeCurrentContent(this);
                ContentFrame.Content = null;
                return;
            }

            var currentSettingsView = ContentFrame.Content as SettingView;
            var settingsView = currentSettingsView ?? App.GetService<SettingView>();
            settingsView.ApplyPermissions(canConfigureProgram, canManageBattery);
            if (currentSettingsView is null)
            {
                DisposeCurrentContent(this);
                ContentFrame.Content = settingsView;
            }
        }
        /// <summary>
        /// 权限管理
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void UserManagementButton_Click(object sender, RoutedEventArgs e)
        {
            NageTo<UserManagerView>();
        }

        private void Window_Closed(object sender, EventArgs e)
        {
            // 清理虚拟机资源
            ViewModel.Cleanup();

            // 释放当前内容以防止内存泄漏
            DisposeCurrentContent(this);

            MainStorage.SaveManager.Save();
        }

        private void SelectLangBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (MainStorage.Saves.Lang == SelectLangBox.SelectedIndex)
            {
                return;
            }

            MainStorage.Saves.Lang = SelectLangBox.SelectedIndex;
            MainStorage.SaveManager.Save();

            switch (SelectLangBox.SelectedIndex)
            {
                case 0:
                    Properties.Resources.Culture = new System.Globalization.CultureInfo("zh-CN");
                    break;
                case 1:
                    Properties.Resources.Culture = new System.Globalization.CultureInfo("en-US");
                    break;
                case 2:
                    Properties.Resources.Culture = new System.Globalization.CultureInfo("hu");
                    break;
                default:
                    break;
            }

            MessageBox.Show(Properties.Resources.PleaseRestartTheSoftwareForTheChangesToTakeEffect, Properties.Resources.Prompt, MessageBoxButton.OK, MessageBoxImage.Information);

        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            SelectLangBox.SelectedIndex = MainStorage.Saves.Lang;
        }

        private bool _allowClose;
        private bool _closeInProgress;
        private async void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_allowClose) return;
            // Closing is synchronous: cancel now, then close again after authorization and cleanup.
            e.Cancel = true;
            if (_closeInProgress) return;
            _closeInProgress = true;
            try
            {
                if (MessageBox.Show("确定要关闭吗", "关闭确认", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                if (!await App.GetService<IMediator>().Send(new CheckPowerQuery(PowerEnum.关闭软件)))
                {
                    MessageBox.Show("您当前没有权限关闭软件");
                    return;
                }
                IsEnabled = false;
                Title = "正在关闭，请稍候…";
                ViewModel.Cleanup();
                await ((App)Application.Current).StopServicesAsync();
                _allowClose = true;
                Close();
            }
            catch (Exception error)
            {
                IsEnabled = true;
                MessageBox.Show($"关闭程序失败：{error.Message}", "关闭失败");
            }
            finally { _closeInProgress = false; }
        }
        
    }
}
