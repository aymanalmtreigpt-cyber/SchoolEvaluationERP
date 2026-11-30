using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using SchoolEvaluationERP.Services;

namespace SchoolEvaluationERP.Views
{
    public partial class DatabaseBackupView : UserControl, IUnsavedChangesGuard
    {
        private readonly DatabaseBackupService _backupService = new();
        private ServerAutoBackupOverview? _serverOverview;
        private bool _isUpdatingFolderFilter;
        private readonly DispatcherTimer _unlockCountdownTimer = new()
        {
            Interval = TimeSpan.FromSeconds(1)
        };

        public bool HasUnsavedChanges =>
            AuthService.CurrentSession?.IsAdmin == true &&
            _serverOverview != null &&
            TxtServerAutoBackupRoot != null &&
            !string.Equals(
                (TxtServerAutoBackupRoot.Text ?? string.Empty).Trim(),
                (_serverOverview.EffectiveRootDir ?? string.Empty).Trim(),
                StringComparison.OrdinalIgnoreCase);

        public async Task<bool> ConfirmSaveOrDiscardBeforeLeaveAsync(string actionLabel = "مغادرة الصفحة")
        {
            if (!HasUnsavedChanges)
                return true;

            var choice = UnsavedChangesPromptHelper.ShowSaveDiscardCancelPrompt(
                "مسار السيرفر غير محفوظ",
                "قمت بتعديل مسار مجلد النسخ الاحتياطية على السيرفر ولم تضغط على (💾 حفظ مسار السيرفر) بعد.",
                actionLabel);

            if (choice == MessageBoxResult.Yes)
            {
                string rawPath = (TxtServerAutoBackupRoot.Text ?? string.Empty).Trim();
                var (ok, msg, _) = await _backupService.SaveCustomServerBackupRootAsync(rawPath);
                if (!ok)
                {
                    MessageBox.Show(msg, "تنبيه مسار السيرفر", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return false;
                }
                await RefreshServerAutoBackupsAsync();
                return true;
            }

            if (choice == MessageBoxResult.No)
            {
                if (_serverOverview != null)
                {
                    TxtServerAutoBackupRoot.Text = _serverOverview.EffectiveRootDir;
                }
                return true;
            }

            return false;
        }

        public DatabaseBackupView()
        {
            InitializeComponent();

            string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string defaultFileName = $"SchoolEvaluationDB_Backup_{DateTime.Now:yyyy-MM-dd_HH-mm}.erpbackup";
            TxtBackupTargetPath.Text = Path.Combine(desktopDir, defaultFileName);

            _unlockCountdownTimer.Tick += (_, _) => RefreshSensitiveUnlockBadge();

            Loaded += async (_, _) =>
            {
                RefreshSensitiveUnlockBadge();
                await RefreshAllPageDataAsync();
            };

            Unloaded += (_, _) => _unlockCountdownTimer.Stop();
        }

        private void RefreshSensitiveUnlockBadge()
        {
            if (AuthService.IsSensitiveBackupActionUnlocked())
            {
                var rem = AuthService.GetSensitiveBackupUnlockRemaining();
                TxtSensitiveUnlockTimer.Text = $"🔓 الحذف والاستعادة مفعّلان مؤقتاً ({rem.Minutes:00}:{rem.Seconds:00})";
                BadgeSensitiveUnlockTimer.Visibility = Visibility.Visible;
                if (!_unlockCountdownTimer.IsEnabled)
                    _unlockCountdownTimer.Start();
            }
            else
            {
                BadgeSensitiveUnlockTimer.Visibility = Visibility.Collapsed;
                _unlockCountdownTimer.Stop();
            }
        }

        private bool EnsureAdminPasswordConfirmedForSensitiveAction(string actionLabel)
        {
            if (AuthService.CurrentSession?.IsAdmin != true)
            {
                MessageBox.Show("عذراً، هذه العملية مخصصة لمدير النظام (Admin) فقط.", "تنبيه صلاحيات", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (AuthService.IsSensitiveBackupActionUnlocked())
            {
                RefreshSensitiveUnlockBadge();
                return true;
            }

            var dlg = new AdminPasswordConfirmDialog(actionLabel)
            {
                Owner = Window.GetWindow(this)
            };

            bool unlocked = dlg.ShowDialog() == true;
            RefreshSensitiveUnlockBadge();
            return unlocked;
        }

        private void BtnLockSensitiveNow_Click(object sender, RoutedEventArgs e)
        {
            AuthService.LockSensitiveBackupActionsNow();
            RefreshSensitiveUnlockBadge();
        }

        private async Task RefreshAllPageDataAsync()
        {
            await RefreshDatabaseStatsAsync();
            await RefreshServerAutoBackupsAsync();
        }

        private async Task RefreshDatabaseStatsAsync()
        {
            try
            {
                var stats = await _backupService.GetDatabaseStatsAsync();
                TxtDbConnectionInfo.Text = $"قاعدة البيانات النشطة: {stats.DatabaseName}   |   الخادم (Server): {stats.ServerName}";
                TxtStatBranchesCats.Text = $"{stats.BranchesCount} فرع / {stats.CategoriesCount} فئة";
                TxtStatEvaluators.Text = $"{stats.EvaluatorsCount} مقيم";
                TxtStatEmployees.Text = $"{stats.EmployeesCount} موظف";
                TxtStatTemplates.Text = $"{stats.TemplatesCount} قالب";
                TxtStatRecords.Text = $"{stats.MonthlyRecordsCount} سجل";
                TxtStatUsers.Text = $"{stats.UsersCount} مستخدم";
            }
            catch (Exception ex)
            {
                TxtDbConnectionInfo.Text = $"تعذر قراءة إحصائيات قاعدة البيانات: {ex.Message}";
            }
        }

        private async Task RefreshServerAutoBackupsAsync(string? keepSelectedFolderName = null)
        {
            try
            {
                string? prevSelectedFolder = keepSelectedFolderName
                    ?? (CmbServerMonthFolder.SelectedItem as ServerMonthFolderOption)?.FolderName;

                var overview = await _backupService.GetServerAutoBackupOverviewAsync();
                _serverOverview = overview;

                TxtServerAutoBackupRoot.Text = overview.EffectiveRootDir;
                BtnOpenServerFolderLocal.Visibility = (!string.IsNullOrWhiteSpace(overview.EffectiveRootDir) && Directory.Exists(overview.EffectiveRootDir))
                    ? Visibility.Visible
                    : Visibility.Collapsed;

                int monthsCount = Math.Max(0, overview.MonthFolders.Count - 1);
                long totalBytes = overview.Files.Sum(f => f.SizeBytes);
                TxtServerArchiveSummaryBadge.Text =
                    $"مجلدات الشهور: {monthsCount}  |  النسخ المحفوظة: {overview.Files.Count} ({ServerBackupFileItem.FormatBytes(totalBytes)})";

                if (overview.IsTodayBackedUp)
                {
                    BannerServerAutoStatus.Background = new SolidColorBrush(Color.FromRgb(236, 253, 245));
                    BannerServerAutoStatus.BorderBrush = new SolidColorBrush(Color.FromRgb(110, 231, 183));
                    TxtServerAutoStatus.Foreground = new SolidColorBrush(Color.FromRgb(6, 95, 70));
                    TxtServerAutoStatus.Text = !string.IsNullOrWhiteSpace(overview.LastAutoBackupStatusText)
                        ? overview.LastAutoBackupStatusText
                        : $"✔ نسخة اليوم ({overview.ServerTodayDateKey}) محفوظة على السيرفر.";
                }
                else
                {
                    BannerServerAutoStatus.Background = new SolidColorBrush(Color.FromRgb(255, 251, 235));
                    BannerServerAutoStatus.BorderBrush = new SolidColorBrush(Color.FromRgb(252, 211, 77));
                    TxtServerAutoStatus.Foreground = new SolidColorBrush(Color.FromRgb(146, 64, 14));
                    TxtServerAutoStatus.Text = !string.IsNullOrWhiteSpace(overview.LastAutoBackupStatusText) && overview.LastAutoBackupStatusText.StartsWith("⚠")
                        ? overview.LastAutoBackupStatusText
                        : $"⏳ لم تُحفظ نسخة اليوم ({overview.ServerTodayDateKey}) بعد أو أنها قيد التنفيذ في الخلفية الآن — يمكنك الضغط على «حفظ نسخة على السيرفر الآن».";
                }

                _isUpdatingFolderFilter = true;
                CmbServerMonthFolder.ItemsSource = overview.MonthFolders;

                ServerMonthFolderOption? matchedFolder = null;
                if (!string.IsNullOrWhiteSpace(prevSelectedFolder))
                {
                    matchedFolder = overview.MonthFolders.FirstOrDefault(
                        m => !m.IsAllOption && string.Equals(m.FolderName, prevSelectedFolder, StringComparison.OrdinalIgnoreCase));
                }

                CmbServerMonthFolder.SelectedItem = matchedFolder ?? overview.MonthFolders.FirstOrDefault();
                _isUpdatingFolderFilter = false;

                ApplyServerMonthFilter();
            }
            catch (Exception ex)
            {
                TxtServerAutoStatus.Text = $"⚠ تعذر قراءة أرشيف النسخ التلقائية من السيرفر: {ex.Message}";
            }
        }

        private void ApplyServerMonthFilter()
        {
            if (_serverOverview == null) return;

            var selectedOpt = CmbServerMonthFolder.SelectedItem as ServerMonthFolderOption;
            bool isSpecificMonth = selectedOpt != null && !selectedOpt.IsAllOption;

            BtnClearSelectedMonthFolder.IsEnabled = isSpecificMonth && selectedOpt!.FilesCount > 0;
            BtnClearSelectedMonthFolder.Content = isSpecificMonth
                ? $"🧹 تفريغ / حذف نسخ مجلد ({selectedOpt!.FolderName})..."
                : "🧹 تفريغ / حذف نسخ الشهر المحدد يدوياً...";

            List<ServerBackupFileItem> filtered = isSpecificMonth
                ? _serverOverview.Files
                    .Where(f => string.Equals(f.MonthFolderName, selectedOpt!.FolderName, StringComparison.OrdinalIgnoreCase))
                    .ToList()
                : _serverOverview.Files.ToList();

            for (int i = 0; i < filtered.Count; i++)
            {
                filtered[i].RowNumber = i + 1;
            }

            GridServerAutoBackups.ItemsSource = filtered;
        }

        private void CmbServerMonthFolder_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingFolderFilter) return;
            ApplyServerMonthFilter();
        }

        private async void BtnRefreshStats_Click(object sender, RoutedEventArgs e)
        {
            await RefreshAllPageDataAsync();
        }

        private async void BtnSaveServerRootPath_Click(object sender, RoutedEventArgs e)
        {
            if (AuthService.CurrentSession?.IsAdmin != true)
            {
                MessageBox.Show("عذراً، هذه الميزة مخصصة لمدير النظام (Admin) فقط.", "تنبيه صلاحيات", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string rawPath = TxtServerAutoBackupRoot.Text.Trim();
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                MessageBox.Show("يرجى كتابة مسار المجلد على قرص السيرفر (مثال: D:\\SchoolERP_Backups) أو الضغط على زر «المسار الافتراضي».", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            BtnSaveServerRootPath.IsEnabled = false;
            var (ok, msg, _) = await _backupService.SaveCustomServerBackupRootAsync(rawPath);
            BtnSaveServerRootPath.IsEnabled = true;

            MessageBox.Show(msg, ok ? "تم حفظ مسار السيرفر" : "تنبيه مسار السيرفر", MessageBoxButton.OK,
                ok ? MessageBoxImage.Information : MessageBoxImage.Warning);

            if (ok)
            {
                await RefreshServerAutoBackupsAsync();
            }
        }

        private async void BtnResetServerRootPath_Click(object sender, RoutedEventArgs e)
        {
            if (AuthService.CurrentSession?.IsAdmin != true) return;

            var confirm = MessageBox.Show(
                "هل تريد إعادة مسار الحفظ التلقائي إلى المجلد الآمن الافتراضي لـ SQL Server على السيرفر؟",
                "استعادة المسار الافتراضي",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            var (ok, msg, _) = await _backupService.SaveCustomServerBackupRootAsync(null);
            MessageBox.Show(msg, ok ? "تمت الاستعادة" : "تنبيه", MessageBoxButton.OK,
                ok ? MessageBoxImage.Information : MessageBoxImage.Warning);

            if (ok)
            {
                await RefreshServerAutoBackupsAsync();
            }
        }

        private void BtnOpenServerFolderLocal_Click(object sender, RoutedEventArgs e)
        {
            string root = TxtServerAutoBackupRoot.Text.Trim();
            if (!string.IsNullOrWhiteSpace(root) && Directory.Exists(root))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{root}\"",
                    UseShellExecute = true
                });
            }
        }

        private async void BtnTriggerServerBackupNow_Click(object sender, RoutedEventArgs e)
        {
            if (AuthService.CurrentSession?.IsAdmin != true)
            {
                MessageBox.Show("عذراً، هذه الميزة مخصصة لمدير النظام (Admin) فقط.", "تنبيه صلاحيات", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            BtnTriggerServerBackupNow.IsEnabled = false;
            string origText = BtnTriggerServerBackupNow.Content?.ToString() ?? "⚡ حفظ نسخة على السيرفر الآن";
            BtnTriggerServerBackupNow.Content = "⏳ جاري حفظ النسخة على السيرفر...";
            await MainWindow.ShowGlobalBusyAsync(
                "جاري إنشاء وحفظ النسخة الاحتياطية على قرص السيرفر...",
                "يتم حفظ ملف قاعدة البيانات (.bak) داخل مجلد الشهر الحالي على السيرفر...");

            (bool ok, string msg) res;
            try
            {
                res = await _backupService.CreateManualServerBackupNowAsync();
                await RefreshServerAutoBackupsAsync();
            }
            finally
            {
                MainWindow.HideGlobalBusy();
                BtnTriggerServerBackupNow.Content = origText;
                BtnTriggerServerBackupNow.IsEnabled = true;
            }

            MessageBox.Show(res.msg, res.ok ? "تم الحفظ على السيرفر" : "تنبيه النسخ الاحتياطي", MessageBoxButton.OK,
                res.ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }

        private async void BtnRestoreRowServerBackup_Click(object sender, RoutedEventArgs e)
        {
            if (AuthService.CurrentSession?.IsAdmin != true) return;
            if (sender is not Button btn || btn.DataContext is not ServerBackupFileItem item)
                return;

            if (!EnsureAdminPasswordConfirmedForSensitiveAction($"استعادة نسخة السيرفر ({item.FileName})"))
                return;

            var confirm = MessageBox.Show(
                $"هل أنت متأكد من استعادة قاعدة البيانات بالكامل من نسخة السيرفر التالية؟\n\n" +
                $"• مجلد الشهر: {item.MonthFolderName}\n" +
                $"• الملف: {item.FileName}\n" +
                $"• تاريخ الحفظ: {item.CreatedAtDisplay}  ({item.SizeDisplay})\n\n" +
                "⚠️ سيتم استبدال البيانات الحالية ببيانات هذه النسخة (مع حفظ نسخة أمان تلقائية للوضع الحالي قبل الاستعادة).",
                "تأكيد استعادة نسخة من السيرفر",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);

            if (confirm != MessageBoxResult.Yes) return;
            if (!EnsureAdminPasswordConfirmedForSensitiveAction($"استعادة نسخة السيرفر ({item.FileName})")) return;

            btn.IsEnabled = false;
            await MainWindow.ShowGlobalBusyAsync(
                $"جاري استعادة قاعدة البيانات من نسخة السيرفر ({item.FileName})...",
                "يتم أولاً حفظ نسخة أمان تلقائية للوضع الحالي على السيرفر ثم استعادة جميع البيانات...");

            (bool ok, string msg) res;
            try
            {
                res = await _backupService.RestoreServerSideBackupAsync(item.FullServerPath);
                await RefreshAllPageDataAsync();
            }
            finally
            {
                MainWindow.HideGlobalBusy();
                btn.IsEnabled = true;
            }

            MessageBox.Show(res.msg, res.ok ? "تمت الاستعادة بنجاح" : "تنبيه الاستعادة", MessageBoxButton.OK,
                res.ok ? MessageBoxImage.Information : MessageBoxImage.Error);
        }

        private async void BtnDeleteRowServerBackup_Click(object sender, RoutedEventArgs e)
        {
            if (AuthService.CurrentSession?.IsAdmin != true) return;
            if (sender is not Button btn || btn.DataContext is not ServerBackupFileItem item)
                return;

            if (!EnsureAdminPasswordConfirmedForSensitiveAction($"حذف ملف النسخة ({item.FileName}) من السيرفر"))
                return;

            string extraWarn = item.IsClosedMonthArchive
                ? "\n\n⚠️ تنبيه: هذه نسخة أرشيفية لأحد الشهور المغلقة والمعتمدة!"
                : string.Empty;

            var confirm = MessageBox.Show(
                $"هل أنت متأكد من الحذف النهائي لملف النسخة الاحتياطية التالي من قرص السيرفر؟\n\n" +
                $"• المجلد: {item.MonthFolderName}\n" +
                $"• الملف: {item.FileName} ({item.SizeDisplay}){extraWarn}",
                "تأكيد الحذف اليدوي للنسخة",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);

            if (confirm != MessageBoxResult.Yes) return;
            if (!EnsureAdminPasswordConfirmedForSensitiveAction($"حذف ملف النسخة ({item.FileName}) من السيرفر")) return;

            btn.IsEnabled = false;
            var (ok, msg) = await _backupService.DeleteServerBackupFileAsync(item.FullServerPath);
            btn.IsEnabled = true;

            await RefreshServerAutoBackupsAsync(keepSelectedFolderName: item.MonthFolderName);

            MessageBox.Show(msg, ok ? "تم حذف النسخة" : "تنبيه", MessageBoxButton.OK,
                ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }

        private async void BtnClearSelectedMonthFolder_Click(object sender, RoutedEventArgs e)
        {
            if (AuthService.CurrentSession?.IsAdmin != true) return;
            if (CmbServerMonthFolder.SelectedItem is not ServerMonthFolderOption selectedFolder || selectedFolder.IsAllOption)
            {
                MessageBox.Show("يرجى اختيار مجلد شهر محدد من القائمة أولاً لتفريغ نسخه.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (_serverOverview == null) return;

            if (!EnsureAdminPasswordConfirmedForSensitiveAction($"تفريغ نسخ مجلد الشهر ({selectedFolder.FolderName})"))
                return;

            var monthFiles = _serverOverview.Files
                .Where(f => string.Equals(f.MonthFolderName, selectedFolder.FolderName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (monthFiles.Count == 0) return;

            int closedArchivesCount = monthFiles.Count(f => f.IsClosedMonthArchive);
            bool keepClosedArchives = false;

            if (closedArchivesCount > 0 && closedArchivesCount < monthFiles.Count)
            {
                var choice = MessageBox.Show(
                    $"مجلد الشهر ({selectedFolder.FolderName}) يحتوي على ({monthFiles.Count}) نسخة بحجم إجمالي ({ServerBackupFileItem.FormatBytes(selectedFolder.TotalSizeBytes)})، " +
                    $"من ضمنها ({closedArchivesCount}) نسخة أرشيفية لإغلاق الشهر المعتمد.\n\n" +
                    "• اضغط (نعم): لحذف النسخ اليومية فقط والاحتفاظ بنسخة إغلاق الشهر المعتمدة (موصى به).\n" +
                    "• اضغط (لا): لتفريغ وحذف جميع النسخ داخل مجلد هذا الشهر بالكامل.\n" +
                    "• اضغط (إلغاء): للتراجع وعدم حذف أي ملف.",
                    $"تفريغ نسخ شهر ({selectedFolder.FolderName})",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question,
                    MessageBoxResult.Cancel);

                if (choice == MessageBoxResult.Cancel) return;
                keepClosedArchives = (choice == MessageBoxResult.Yes);
            }
            else
            {
                var confirm = MessageBox.Show(
                    $"هل أنت متأكد من تفريغ وحذف جميع النسخ الاحتياطية ({monthFiles.Count} نسخة — {ServerBackupFileItem.FormatBytes(selectedFolder.TotalSizeBytes)}) الموجودة داخل مجلد الشهر ({selectedFolder.FolderName}) من قرص السيرفر؟",
                    $"تأكيد تفريغ مجلد ({selectedFolder.FolderName})",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning,
                    MessageBoxResult.No);

                if (confirm != MessageBoxResult.Yes) return;
                keepClosedArchives = false;
            }

            if (!EnsureAdminPasswordConfirmedForSensitiveAction($"تفريغ نسخ مجلد الشهر ({selectedFolder.FolderName})"))
                return;

            BtnClearSelectedMonthFolder.IsEnabled = false;
            await MainWindow.ShowGlobalBusyAsync(
                $"جاري تفريغ وحذف نسخ مجلد الشهر ({selectedFolder.FolderName})...",
                "يرجى الانتظار بينما يتم تنظيف الملفات المحددة من قرص السيرفر...");

            (bool ok, string msg) res;
            try
            {
                res = await _backupService.DeleteServerMonthFolderBackupsAsync(
                    selectedFolder.FolderFullPath,
                    selectedFolder.FolderName,
                    keepClosedArchives);
                await RefreshServerAutoBackupsAsync();
            }
            finally
            {
                MainWindow.HideGlobalBusy();
                BtnClearSelectedMonthFolder.IsEnabled = true;
            }

            MessageBox.Show(res.msg, res.ok ? "تم تفريغ نسخ الشهر" : "تنبيه", MessageBoxButton.OK,
                res.ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }

        private void BtnBrowseBackupTarget_Click(object sender, RoutedEventArgs e)
        {
            var sfd = new SaveFileDialog
            {
                Title = "تحديد مكان تخزين النسخة الاحتياطية الخارجية",
                Filter = "Portable ERP Backup (*.erpbackup)|*.erpbackup|SQL Server Backup (*.bak)|*.bak",
                FileName = $"SchoolEvaluationDB_Backup_{DateTime.Now:yyyy-MM-dd_HH-mm}.erpbackup"
            };

            if (!string.IsNullOrWhiteSpace(TxtBackupTargetPath.Text))
            {
                string? dir = Path.GetDirectoryName(TxtBackupTargetPath.Text);
                if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                {
                    sfd.InitialDirectory = dir;
                }
            }

            if (sfd.ShowDialog() == true)
            {
                TxtBackupTargetPath.Text = sfd.FileName;
            }
        }

        private async void BtnExecuteBackup_Click(object sender, RoutedEventArgs e)
        {
            if (AuthService.CurrentSession?.IsAdmin != true)
            {
                MessageBox.Show("عذراً، هذه الميزة مخصصة لمدير النظام (Admin) فقط.", "تنبيه صلاحيات", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string targetPath = TxtBackupTargetPath.Text.Trim();
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                BtnBrowseBackupTarget_Click(sender, e);
                targetPath = TxtBackupTargetPath.Text.Trim();
                if (string.IsNullOrWhiteSpace(targetPath))
                    return;
            }

            BtnExecuteBackup.IsEnabled = false;
            BtnExecuteBackup.Content = "⏳ جاري إنشاء النسخة الخارجية...";
            await MainWindow.ShowGlobalBusyAsync(
                "جاري تصدير وحفظ النسخة الاحتياطية الخارجية...",
                "يرجى الانتظار بينما يتم تجميع وتوقيع وحفظ جميع جداول قاعدة البيانات...");

            (bool isSuccess, string message) backupRes;
            try
            {
                backupRes = await Task.Run(() => _backupService.CreateBackupAsync(targetPath));
            }
            finally
            {
                MainWindow.HideGlobalBusy();
                BtnExecuteBackup.IsEnabled = true;
                BtnExecuteBackup.Content = "💾 إنشاء وحفظ النسخة الخارجية الآن";
            }

            var (isSuccess, message) = backupRes;

            BannerBackupStatus.Visibility = Visibility.Visible;
            if (isSuccess)
            {
                BannerBackupStatus.Background = new SolidColorBrush(Color.FromRgb(236, 253, 245));
                BannerBackupStatus.BorderBrush = new SolidColorBrush(Color.FromRgb(167, 243, 208));
                TxtBackupStatusMessage.Foreground = new SolidColorBrush(Color.FromRgb(4, 120, 87));
                TxtBackupStatusMessage.Text = $"✔ {message}";

                var openFolder = MessageBox.Show(
                    $"{message}\n\nهل تريد فتح المجلد الذي حُفظت فيه النسخة الاحتياطية؟",
                    "تم إنشاء النسخة الاحتياطية بنجاح",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information);

                if (openFolder == MessageBoxResult.Yes)
                {
                    string? folder = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = "explorer.exe",
                            Arguments = $"/select,\"{targetPath}\"",
                            UseShellExecute = true
                        });
                    }
                }
            }
            else
            {
                BannerBackupStatus.Background = new SolidColorBrush(Color.FromRgb(254, 242, 242));
                BannerBackupStatus.BorderBrush = new SolidColorBrush(Color.FromRgb(254, 202, 202));
                TxtBackupStatusMessage.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));
                TxtBackupStatusMessage.Text = $"⚠ {message}";

                MessageBox.Show(message, "تنبيه النسخ الاحتياطي", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnBrowseRestoreSource_Click(object sender, RoutedEventArgs e)
        {
            var ofd = new OpenFileDialog
            {
                Title = "اختيار ملف النسخة الاحتياطية لاستعادة قاعدة البيانات",
                Filter = "ملفات النسخ الاحتياطي (*.bak;*.erpbackup)|*.bak;*.erpbackup|SQL Server Backup (*.bak)|*.bak|Portable ERP Backup (*.erpbackup)|*.erpbackup"
            };

            if (ofd.ShowDialog() == true)
            {
                TxtRestoreSourcePath.Text = ofd.FileName;
            }
        }

        private async void BtnExecuteRestore_Click(object sender, RoutedEventArgs e)
        {
            if (AuthService.CurrentSession?.IsAdmin != true)
            {
                MessageBox.Show("عذراً، استعادة قاعدة البيانات مخصصة لمدير النظام (Admin) فقط.", "تنبيه صلاحيات", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string sourcePath = TxtRestoreSourcePath.Text.Trim();
            if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            {
                BtnBrowseRestoreSource_Click(sender, e);
                sourcePath = TxtRestoreSourcePath.Text.Trim();
                if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
                    return;
            }

            if (!EnsureAdminPasswordConfirmedForSensitiveAction($"استعادة قاعدة البيانات من ملف خارجي ({Path.GetFileName(sourcePath)})"))
                return;

            var confirm = MessageBox.Show(
                $"هل أنت متأكد من استعادة قاعدة البيانات من الملف التالي؟\n\n{sourcePath}\n\n" +
                "⚠️ تنبيه: سيتم استبدال جميع البيانات الحالية في النظام بالبيانات الموجودة داخل هذه النسخة الاحتياطية.",
                "تأكيد استعادة النسخة الاحتياطية",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes)
                return;
            if (!EnsureAdminPasswordConfirmedForSensitiveAction($"استعادة قاعدة البيانات من ملف خارجي ({Path.GetFileName(sourcePath)})"))
                return;

            BtnExecuteRestore.IsEnabled = false;
            BtnExecuteRestore.Content = "⏳ جاري استعادة قاعدة البيانات...";
            await MainWindow.ShowGlobalBusyAsync(
                "جاري التحقق من الملف واستعادة قاعدة البيانات...",
                "يتم فحص سلامة النسخة وحفظ نسخة أمان تلقائية على السيرفر قبل استرجاع جميع الجداول...");

            (bool isSuccess, string message) restoreRes;
            try
            {
                restoreRes = await Task.Run(() => _backupService.RestoreBackupAsync(sourcePath));
                if (restoreRes.isSuccess)
                {
                    MainWindow.UpdateGlobalBusyText("جاري تحديث الإحصائيات والبيانات...");
                    await RefreshAllPageDataAsync();
                }
            }
            finally
            {
                MainWindow.HideGlobalBusy();
                BtnExecuteRestore.IsEnabled = true;
                BtnExecuteRestore.Content = "♻️ استعادة قاعدة البيانات من الملف الخارجي الآن";
            }

            var (isSuccess, message) = restoreRes;

            BannerRestoreStatus.Visibility = Visibility.Visible;
            if (isSuccess)
            {
                BannerRestoreStatus.Background = new SolidColorBrush(Color.FromRgb(236, 253, 245));
                BannerRestoreStatus.BorderBrush = new SolidColorBrush(Color.FromRgb(167, 243, 208));
                TxtRestoreStatusMessage.Foreground = new SolidColorBrush(Color.FromRgb(4, 120, 87));
                TxtRestoreStatusMessage.Text = $"✔ {message}";

                MessageBox.Show(
                    $"{message}\n\nتم تحديث جميع الجداول والإحصائيات بنجاح.",
                    "تمت الاستعادة بنجاح",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            else
            {
                BannerRestoreStatus.Background = new SolidColorBrush(Color.FromRgb(254, 242, 242));
                BannerRestoreStatus.BorderBrush = new SolidColorBrush(Color.FromRgb(254, 202, 202));
                TxtRestoreStatusMessage.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));
                TxtRestoreStatusMessage.Text = $"⚠ {message}";

                MessageBox.Show(message, "خطأ في الاستعادة", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
