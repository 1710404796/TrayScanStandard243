using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Serilog;
using TrayScanStandard.Utils;

namespace TrayScanStandard.View
{
    public partial class LockScreenView : UserControl
    {
        private bool _isLoggingIn;

        public LockScreenView()
        {
            InitializeComponent();
        }

        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            FocusInput();
        }

        private void UserControl_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (IsLoaded && IsVisible)
            {
                RfidInput.Clear();
                LoginErrorText.Text = string.Empty;
                FocusInput();
            }
        }

        private void UserControl_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            FocusInput();
        }

        private async void RfidInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                await LoginAsync();
            }
        }

        private void RfidInput_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (RfidInput.Password.Length > 0)
            {
                LoginErrorText.Text = string.Empty;
            }
        }

        private async void LoginButton_Click(object sender, RoutedEventArgs e)
        {
            await LoginAsync();
        }

        private async Task LoginAsync()
        {
            if (_isLoggingIn)
            {
                return;
            }

            var rfid = RfidInput.Password;
            RfidInput.Clear();
            if (string.IsNullOrWhiteSpace(rfid))
            {
                LoginErrorText.Text = Properties.Resources.RFCannotBeEmpty;
                FocusInput();
                return;
            }

            _isLoggingIn = true;
            LoginButton.IsEnabled = false;
            RfidInput.IsEnabled = false;
            try
            {
                if (await LoginHelper.Login(rfid))
                {
                    MainWindow.NageTo<LogDashBoardView>();
                }
            }
            catch (Exception exception)
            {
                Log.Error(exception, "RFID 登录失败");
                LoginErrorText.Text = Properties.Resources.AnErrorOccurredWhileProcessingTheRequest;
            }
            finally
            {
                _isLoggingIn = false;
                LoginButton.IsEnabled = true;
                RfidInput.IsEnabled = true;
                FocusInput();
            }
        }

        private void FocusInput()
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (IsVisible && RfidInput.IsEnabled)
                {
                    Keyboard.Focus(RfidInput);
                }
            }));
        }
    }
}
