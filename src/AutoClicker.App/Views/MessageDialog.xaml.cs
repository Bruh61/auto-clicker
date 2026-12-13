using System.Windows;

namespace AutoClicker.App.Views;

public partial class MessageDialog : Window
{
    public MessageDialog(string title, string message, string confirmText, bool showCancel, bool danger)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
        CancelButton.Visibility = showCancel ? Visibility.Visible : Visibility.Collapsed;
        if (danger) ConfirmButton.Style = (Style)FindResource("DangerButton");
        if (Owner is null) WindowStartupLocation = WindowStartupLocation.CenterScreen;
        MouseLeftButtonDown += (_, _) => DragMove();
    }

    private void OnConfirm(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
