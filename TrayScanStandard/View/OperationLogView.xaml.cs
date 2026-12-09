using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TrayScanStandard.ViewModel;

namespace TrayScanStandard.View
{
    public partial class OperationLogView : Page
    {
        public OperationLogViewModel ViewModel { get; }

        public OperationLogView()
        {
            DataContext = this;
            ViewModel = App.GetService<OperationLogViewModel>();
            InitializeComponent();
        }

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            await ViewModel.ActivateAsync();
        }

        private void Page_Unloaded(object sender, RoutedEventArgs e)
        {
            ViewModel.Deactivate();
        }

        private void PageNumberTextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ViewModel.GoToPageCommand.Execute(null);
                e.Handled = true;
            }
        }
    }
}
