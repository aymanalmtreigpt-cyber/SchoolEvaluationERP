using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SchoolEvaluationERP.Models;
using SchoolEvaluationERP.Services;
using SchoolEvaluationERP.Views;

namespace SchoolEvaluationERP
{
    public partial class MainWindow : Window
    {
        private readonly List<Button> _navButtons;
        private bool _isSidebarCollapsed;
        private double _savedSidebarWidth = 260;
        private bool _bypassClosingPrompt;
        private bool _isClosingConfirmationInProgress;
        private bool _isNavigationInProgress;

        public MainWindow()
        {
            InitializeComponent();
            Closing += MainWindow_Closing;

            _navButtons = new List<Button>
            {
                NavHomeDashboard,
                NavMasterData,
                NavIncentiveBasics,
                NavTemplates,
                NavScoreEntry,
                NavScoreBalancing,
                NavHistoryLog,
                NavFinalReport,
                NavUserManagement,
                NavDatabaseBackup
            };

            ApplyUserSessionAndPermissions();
        }

        public static async Task ShowGlobalBusyAsync(string title, string subtitle = "يرجى الانتظار قليلاً حتى تكتمل العملية...")
        {
            if (Application.Current?.MainWindow is MainWindow mw)
            {
                mw.SetBusyOverlayInternal(true, title, subtitle);
                await mw.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
            }
        }

        public static void UpdateGlobalBusyText(string title, string? subtitle = null)
        {
            if (Application.Current?.MainWindow is MainWindow mw)
            {
                mw.SetBusyOverlayInternal(true, title, subtitle);
            }
        }

        public static void HideGlobalBusy()
        {
            if (Application.Current?.MainWindow is MainWindow mw)
            {
                mw.SetBusyOverlayInternal(false, null, null);
            }
        }

        private void SetBusyOverlayInternal(bool isVisible, string? title, string? subtitle)
        {
            if (GlobalBusyOverlay == null) return;

            if (isVisible)
            {
                if (!string.IsNullOrWhiteSpace(title))
                    TxtGlobalBusyTitle.Text = title;
                if (!string.IsNullOrWhiteSpace(subtitle))
                    TxtGlobalBusySubtitle.Text = subtitle;

                if (GlobalBusyOverlay.Visibility != Visibility.Visible)
                {
                    GlobalBusyOverlay.Visibility = Visibility.Visible;
                    var spinAnim = new DoubleAnimation(0, 360, new Duration(TimeSpan.FromSeconds(0.85)))
                    {
                        RepeatBehavior = RepeatBehavior.Forever
                    };
                    GlobalSpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, spinAnim);
                }
            }
            else
            {
                GlobalSpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, null);
                GlobalBusyOverlay.Visibility = Visibility.Collapsed;
            }
        }

        private void BtnToggleSidebar_Click(object sender, RoutedEventArgs e)
        {
            if (!_isSidebarCollapsed)
            {
                if (ColSidebar.ActualWidth >= 195)
                    _savedSidebarWidth = ColSidebar.ActualWidth;

                ColSidebar.MinWidth = 0;
                ColSidebar.Width = new GridLength(0);
                SidebarContainer.Visibility = Visibility.Collapsed;
                SidebarSplitter.Visibility = Visibility.Collapsed;
                BtnToggleSidebar.Content = "☰ إظهار القائمة";
                _isSidebarCollapsed = true;
            }
            else
            {
                SidebarContainer.Visibility = Visibility.Visible;
                SidebarSplitter.Visibility = Visibility.Visible;
                ColSidebar.MinWidth = 195;
                ColSidebar.Width = new GridLength(_savedSidebarWidth);
                BtnToggleSidebar.Content = "☰ القائمة";
                _isSidebarCollapsed = false;
            }
        }

        private void ApplyUserSessionAndPermissions()
        {
            var session = AuthService.CurrentSession;
            if (session == null)
            {
                var login = new LoginWindow();
                login.Show();
                Close();
                return;
            }

            TxtCurrentUserName.Text = session.FullName;
            TxtCurrentUserRole.Text = session.IsAdmin ? "مدير النظام (صلاحية كاملة)" : $"مستخدم عادي ({session.Username})";

            foreach (var btn in _navButtons)
            {
                string moduleCode = btn.Tag?.ToString() ?? string.Empty;
                bool canRead = moduleCode switch
                {
                    "HomeDashboard" => true,
                    "DatabaseBackup" => session.IsAdmin,
                    _ => session.HasPermission(moduleCode, "read")
                };

                btn.Visibility = canRead ? Visibility.Visible : Visibility.Collapsed;
            }

            _ = NavigateToModuleAsync("HomeDashboard", NavHomeDashboard);
        }

        private async void NavButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string moduleCode)
            {
                await NavigateToModuleAsync(moduleCode, btn);
            }
        }

        private async Task<bool> ConfirmLeaveCurrentViewAsync(string actionLabel)
        {
            if (MainContentHost.Content is IUnsavedChangesGuard guard && guard.HasUnsavedChanges)
            {
                return await guard.ConfirmSaveOrDiscardBeforeLeaveAsync(actionLabel);
            }

            return true;
        }

        private async void MainWindow_Closing(object? sender, CancelEventArgs e)
        {
            if (_bypassClosingPrompt)
                return;

            if (_isClosingConfirmationInProgress)
            {
                e.Cancel = true;
                return;
            }

            if (MainContentHost.Content is IUnsavedChangesGuard guard && guard.HasUnsavedChanges)
            {
                e.Cancel = true;
                _isClosingConfirmationInProgress = true;
                try
                {
                    bool canProceed = await guard.ConfirmSaveOrDiscardBeforeLeaveAsync("إغلاق البرنامج");
                    if (canProceed)
                    {
                        _bypassClosingPrompt = true;
                        Close();
                    }
                }
                finally
                {
                    _isClosingConfirmationInProgress = false;
                }
            }
        }

        public async void NavigateWithRequest(DashboardNavigationRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.TargetModuleCode))
                return;

            var session = AuthService.CurrentSession;
            if (session == null) return;

            bool allowed = request.TargetModuleCode switch
            {
                "HomeDashboard" => true,
                "DatabaseBackup" => session.IsAdmin,
                _ => session.HasPermission(request.TargetModuleCode, "read")
            };

            if (!allowed)
            {
                MessageBox.Show("عذراً، لا تملك صلاحية الوصول إلى هذه الشاشة. يرجى مراجعة مدير النظام.", "تنبيه صلاحيات", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var targetBtn = _navButtons.FirstOrDefault(b => b.Tag?.ToString() == request.TargetModuleCode);
            if (targetBtn != null)
            {
                await NavigateToModuleAsync(request.TargetModuleCode, targetBtn, request);
            }
        }

        private async Task NavigateToModuleAsync(string moduleCode, Button activeBtn, DashboardNavigationRequest? navRequest = null)
        {
            if (_isNavigationInProgress)
                return;

            _isNavigationInProgress = true;
            try
            {
                if (MainContentHost.Content != null && !await ConfirmLeaveCurrentViewAsync("الانتقال إلى صفحة أخرى"))
                    return;

                foreach (var btn in _navButtons)
                {
                    btn.Background = Brushes.Transparent;
                    btn.Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225));
                }

                activeBtn.Background = new SolidColorBrush(Color.FromRgb(37, 99, 235));
                activeBtn.Foreground = Brushes.White;

                UpdatePermissionBadge(moduleCode);

                switch (moduleCode)
                {
                    case "HomeDashboard":
                        TxtActivePageTitle.Text = "الصفحة الرئيسية — مركز المتابعة الشهري وإنجاز المقيمين";
                        MainContentHost.Content = new HomeDashboardView();
                        break;

                    case "MasterData":
                        TxtActivePageTitle.Text = "صفحة الأساسيات (الهيكل التنظيمي، مجموعات المقيمين، تخصيص الدرجات، الموظفين)";
                        MainContentHost.Content = new MasterDataView(navRequest);
                        break;

                    case "IncentiveBasics":
                        TxtActivePageTitle.Text = "أساسيات الحوافز وتخصيص الحد الأعلى والأدنى لكل فئة";
                        MainContentHost.Content = new IncentiveBasicsView(navRequest);
                        break;

                    case "Templates":
                        TxtActivePageTitle.Text = "إنشاء وتجهيز قوالب التقييم متعددة الأوراق (Excel)";
                        MainContentHost.Content = new TemplatesView(navRequest);
                        break;

                    case "ScoreEntry":
                        TxtActivePageTitle.Text = "إدخال التقييمات الشهرية للموظفين";
                        MainContentHost.Content = new ScoreEntryView(navRequest);
                        break;

                    case "ScoreBalancing":
                        TxtActivePageTitle.Text = "نسب الموازنة ومعالجة نسب التقييم غير المنطقية للمقيمين";
                        MainContentHost.Content = new ScoreBalancingView(navRequest);
                        break;

                    case "HistoryLog":
                        TxtActivePageTitle.Text = "سجل التقييمات الشهرية والأرشيف التاريخي";
                        MainContentHost.Content = new HistoryLogView();
                        break;

                    case "FinalReport":
                        TxtActivePageTitle.Text = "التقرير الشهري النهائي وصرف الحوافز المحاسبية";
                        MainContentHost.Content = new FinalReportView(navRequest);
                        break;

                    case "UserManagement":
                        TxtActivePageTitle.Text = "إدارة المستخدمين وصلاحيات النظام (RBAC)";
                        MainContentHost.Content = new UserManagementView();
                        break;

                    case "DatabaseBackup":
                        TxtActivePageTitle.Text = "إدارة النسخ الاحتياطي واستعادة قاعدة البيانات";
                        MainContentHost.Content = new DatabaseBackupView();
                        break;
                }
            }
            finally
            {
                _isNavigationInProgress = false;
            }
        }

        private void UpdatePermissionBadge(string moduleCode)
        {
            var session = AuthService.CurrentSession;
            if (session == null) return;

            if (moduleCode == "HomeDashboard")
            {
                TxtPermissionsBadge.Text = session.IsAdmin
                    ? "وضع العرض: لوحة الإدارة الشاملة ✔"
                    : "وضع العرض: مستخدم عادي (لوحة مهامك الشهرية) ✔";
                return;
            }

            var allowed = new List<string>();
            if (session.HasPermission(moduleCode, "read")) allowed.Add("قراءة ✔");
            if (session.HasPermission(moduleCode, "insert")) allowed.Add("إضافة ✔");
            if (session.HasPermission(moduleCode, "update")) allowed.Add("تعديل ✔");
            if (session.HasPermission(moduleCode, "delete")) allowed.Add("حذف ✔");

            TxtPermissionsBadge.Text = $"صلاحياتك: {string.Join(" | ", allowed)}";
        }

        private void BtnChangeOwnPassword_Click(object sender, RoutedEventArgs e)
        {
            if (AuthService.CurrentSession == null) return;
            var dlg = new ChangePasswordWindow(AuthService.CurrentSession.UserID, isMandatoryFirstLogin: false)
            {
                Owner = this
            };
            dlg.ShowDialog();
        }

        private async void BtnLogout_Click(object sender, RoutedEventArgs e)
        {
            if (!await ConfirmLeaveCurrentViewAsync("تسجيل الخروج"))
                return;

            _bypassClosingPrompt = true;
            TemplatesView.ClearCopiedCriteriaBuffer();
            AuthService.Logout();
            var login = new LoginWindow();
            login.Show();
            Close();
        }
    }
}
