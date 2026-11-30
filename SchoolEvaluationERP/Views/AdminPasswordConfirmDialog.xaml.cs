using System.Windows;
using SchoolEvaluationERP.Services;

namespace SchoolEvaluationERP.Views
{
    public partial class AdminPasswordConfirmDialog : Window
    {
        private readonly AuthService _authService = new();

        public AdminPasswordConfirmDialog(string actionLabel)
        {
            InitializeComponent();

            string adminName = AuthService.CurrentSession?.FullName ?? "مدير النظام";
            string username = AuthService.CurrentSession?.Username ?? "admin";

            TxtActionDescription.Text = $"الإجراء المطلوب: {actionLabel}";
            TxtAdminIdentityLabel.Text = $"أدخل كلمة مرور مدير النظام ({adminName} — {username}):";

            Loaded += (_, _) => PwdAdminInput.Focus();
        }

        private async void BtnConfirm_Click(object sender, RoutedEventArgs e)
        {
            BannerError.Visibility = Visibility.Collapsed;
            string pwd = PwdAdminInput.Password;

            BtnConfirm.IsEnabled = false;
            var (isValid, err) = await _authService.VerifyCurrentAdminPasswordAndUnlockAsync(pwd);
            BtnConfirm.IsEnabled = true;

            if (!isValid)
            {
                TxtError.Text = err;
                BannerError.Visibility = Visibility.Visible;
                PwdAdminInput.SelectAll();
                PwdAdminInput.Focus();
                return;
            }

            DialogResult = true;
            Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
