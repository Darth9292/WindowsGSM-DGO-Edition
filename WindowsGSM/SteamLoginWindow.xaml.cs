using System.Windows;
using MahApps.Metro.Controls;

namespace WindowsGSM
{
    public partial class SteamLoginWindow : MetroWindow
    {
        private readonly MainWindow _main;

        public SteamLoginWindow(MainWindow main)
        {
            _main = main;
            InitializeComponent();
            LoadSavedAccount();
        }

        private void LoadSavedAccount()
        {
            var steam = new Installer.SteamCMD();
            steam.CreateUserDataTxtIfNotExist();
            string username = steam.SavedUsername;
            UsernameBox.Text = username ?? string.Empty;
            if (string.IsNullOrWhiteSpace(username))
            {
                SavedAccountText.Text = "No Steam account is saved yet.";
            }
            else if (steam.HasSavedPassword)
            {
                SavedAccountText.Text = "Saved account: " + username + ". A password is saved.";
            }
            else
            {
                SavedAccountText.Text = "Saved account: " + username + ". No password is saved.";
            }
        }

        private void SaveAccount_Click(object sender, RoutedEventArgs e)
        {
            var steam = new Installer.SteamCMD();
            string problem = steam.SaveAccount(UsernameBox.Text, PasswordBox.Password);
            PasswordBox.Clear();
            if (!string.IsNullOrEmpty(problem))
            {
                StatusText.Text = problem;
                return;
            }

            LoadSavedAccount();
            StatusText.Text = "Saved. Workshop downloads and server installs will use this account.";
        }

        private void SendCode_Click(object sender, RoutedEventArgs e)
        {
            string code = (GuardCodeBox.Text ?? string.Empty).Trim();
            if (code.Length == 0)
            {
                StatusText.Text = "Type the Steam Guard code first.";
                return;
            }

            bool sent = _main != null && _main.SendSteamGuardCode(code);
            GuardCodeBox.Clear();
            StatusText.Text = sent
                ? "Sent the code to SteamCMD."
                : "SteamCMD is not waiting for a code. Start the install or the mod download first.";
        }
    }
}
