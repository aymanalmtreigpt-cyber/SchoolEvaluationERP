using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SchoolEvaluationERP.Models;
using SchoolEvaluationERP.Services;

namespace SchoolEvaluationERP.Views
{
    public partial class HomeDashboardView : UserControl, INotifyPropertyChanged
    {
        private enum EvalFilterMode
        {
            All = 0,
            DelayedOnly = 1,
            CompletedOnly = 2
        }

        private readonly HomeDashboardService _service = new();
        private HomeDashboardSnapshot? _snapshot;
        private EvalFilterMode _currentFilterMode = EvalFilterMode.All;
        private bool _isInitializing;
        private bool _isFirstLoad = true;
        private int _loadVersion;

        public Visibility BalancingButtonVisibility =>
            (_snapshot?.IsAdminOrSupervisorView == true && _snapshot?.CanOpenBalancing == true && _snapshot?.IsMonthLocked == false)
                ? Visibility.Visible
                : Visibility.Collapsed;

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? propName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));

        public HomeDashboardView()
        {
            _isInitializing = true;
            InitializeComponent();
            DataContext = this;
            _isInitializing = false;

            Loaded += async (_, _) =>
            {
                if (_isFirstLoad)
                {
                    InitializePeriodSelectors();
                    await RefreshDashboardAsync(checkSmartPrior: true);
                    _isFirstLoad = false;
                }
                else
                {
                    await RefreshDashboardAsync(checkSmartPrior: false);
                }
            };
        }

        private void InitializePeriodSelectors()
        {
            _isInitializing = true;

            int currentYear = DateTime.Now.Year;
            CmbDashboardYear.ItemsSource = new List<int> { currentYear - 1, currentYear, currentYear + 1, currentYear + 2 };
            CmbDashboardYear.SelectedItem = currentYear;

            CmbDashboardMonth.ItemsSource = MonthOptionItem.GetAllMonths();
            CmbDashboardMonth.SelectedValue = DateTime.Now.Month;

            _isInitializing = false;
        }

        private async Task RefreshDashboardAsync(bool checkSmartPrior = false)
        {
            if (_isInitializing || !IsLoaded) return;
            if (CmbDashboardYear.SelectedItem is not int year || CmbDashboardMonth.SelectedValue is not int month)
                return;

            int reqVer = ++_loadVersion;
            BtnRefreshDashboard.IsEnabled = false;
            TxtCopyDelayedFeedback.Visibility = Visibility.Collapsed;

            HomeDashboardSnapshot loaded;
            try
            {
                loaded = await _service.LoadDashboardSnapshotAsync(year, month, checkSmartPrior);
            }
            catch (Exception ex)
            {
                BtnRefreshDashboard.IsEnabled = true;
                MessageBox.Show($"تعذر تحميل مؤشرات الصفحة الرئيسية:\n{ex.Message}", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (reqVer != _loadVersion)
                return;

            _snapshot = loaded;
            BtnRefreshDashboard.IsEnabled = true;
            OnPropertyChanged(nameof(BalancingButtonVisibility));

            RenderDashboardSnapshot(loaded);
        }

        private void RenderDashboardSnapshot(HomeDashboardSnapshot snap)
        {
            TxtWelcomeTitle.Text = $"🏠 مرحباً، {snap.CurrentUserFullName} — ملخص شهر ({snap.PeriodLabel})";
            TxtRoleBadge.Text = snap.CurrentUserRoleLabel;
            TxtMonthLockState.Text = snap.MonthStatusBadgeText;

            if (snap.IsMonthLocked)
            {
                BadgeMonthLockState.Background = new SolidColorBrush(Color.FromRgb(254, 242, 242));
                BadgeMonthLockState.BorderBrush = new SolidColorBrush(Color.FromRgb(254, 202, 202));
                TxtMonthLockState.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));
            }
            else
            {
                BadgeMonthLockState.Background = new SolidColorBrush(Color.FromRgb(236, 253, 245));
                BadgeMonthLockState.BorderBrush = new SolidColorBrush(Color.FromRgb(167, 243, 208));
                TxtMonthLockState.Foreground = new SolidColorBrush(Color.FromRgb(4, 120, 87));
            }

            // شريط الاقتراح الذكي للشهر السابق المفتوح
            if (snap.SuggestedPriorOpenMonth != null)
            {
                var p = snap.SuggestedPriorOpenMonth;
                TxtSmartPriorMonth.Text =
                    $"💡 تنبيه ذكي: شهر ({snap.PeriodLabel}) لم يبدأ رصده بعد، بينما شهر ({p.PeriodLabel}) السابق ما زال مفتوحاً وفيه ({p.EnteredTemplatesCount}) تقييم محفوظ — هل تود متابعته؟";
                BtnSwitchToPriorMonth.Content = $"عرض شهر ({p.PeriodLabel}) ⬅";
                BannerSmartPriorMonth.Visibility = Visibility.Visible;
            }
            else
            {
                BannerSmartPriorMonth.Visibility = Visibility.Collapsed;
            }

            // التكيّف بين المدير/المشرف والمقيم العادي
            if (snap.IsAdminOrSupervisorView)
            {
                PanelSupervisorKpis.Visibility = Visibility.Visible;
                PanelEvaluatorPersonalBanner.Visibility = Visibility.Collapsed;
                CardAttentionSection.Visibility = Visibility.Visible;
                ColResponsibleUsers.Visibility = Visibility.Visible;
                BtnCopyDelayedWhatsApp.Visibility = Visibility.Visible;
                CardSideComparison.Visibility = Visibility.Visible;
                SplitterDashboardCols.Visibility = Visibility.Visible;
                ColSideComparison.MinWidth = 270;
                ColSideComparison.Width = new GridLength(3.7, GridUnitType.Star);
                TxtEvaluatorTableTitle.Text = "📊 متابعة إنجاز المقيمين للشهر (انقر مرتين على أي مقيم لفتح استمارته مباشرة)";

                CardKpiExpectedPayout.Visibility = snap.CanViewFinancials ? Visibility.Visible : Visibility.Collapsed;

                TxtKpiContinuingEmps.Text = $"{snap.ContinuingEmployeesCount} موظف";
                TxtKpiContinuingSub.Text = $"المشمولون بالحافز: {snap.IncentiveEligibleEmployeesCount} موظف";

                TxtKpiEvalCompletion.Text = $"{snap.OverallEvaluatorCompletionPercent:0.#}%";
                TxtKpiEvalCompletionSub.Text = $"مكتمل {snap.CompletedTemplatesCount} من {snap.TotalTemplatesCount} قالب  |  متأخر: {snap.PartialTemplatesCount + snap.NotStartedTemplatesCount}";

                TxtKpiOverallAverage.Text = $"{snap.OverallAverageScore:0.##}%";
                ApplyDeltaText(
                    TxtKpiAverageDelta,
                    snap.HasPrevMonthActivity,
                    snap.OverallAverageScore - snap.PrevOverallAverageScore,
                    suffix: "%",
                    prevLabel: snap.PrevPeriodLabel);

                TxtKpiDeservingSummary.Text = $"{snap.DeservingEmployeesCount} مستحق ({snap.DeservingRatePercent:0.#}%)";
                ApplyDeltaText(
                    TxtKpiDeservingDelta,
                    snap.HasPrevMonthActivity,
                    snap.DeservingRatePercent - snap.PrevDeservingRatePercent,
                    suffix: "%",
                    prevLabel: snap.PrevPeriodLabel);

                if (snap.CanViewFinancials)
                {
                    TxtKpiExpectedPayout.Text = $"{snap.ExpectedTotalPayout:N0} ريال";
                    ApplyCurrencyDeltaText(
                        TxtKpiPayoutDelta,
                        snap.HasPrevMonthActivity,
                        snap.ExpectedTotalPayout - snap.PrevExpectedTotalPayout,
                        snap.PrevPeriodLabel);
                }

                // صندوق التنبيهات الذكي
                if (snap.IsMonthLocked)
                {
                    TxtAttentionHeader.Text = "🔒 حالة اعتماد الشهر المالي";
                    TxtAllClearMessage.Text = $"✔ هذا الشهر معتمد ومغلق نهائياً — جميع القيود والأرقام محفوظة ومحمية.";
                    BannerAllClear.Visibility = Visibility.Visible;
                    ItemsAttentionAlerts.ItemsSource = null;
                }
                else if (snap.AttentionAlerts.Count == 0)
                {
                    TxtAttentionHeader.Text = "🔔 تنبيهات تحتاج انتباهك قبل اعتماد وصرف حوافز الشهر";
                    TxtAllClearMessage.Text = "✔ جميع إعدادات الفئات والقوالب والتقييمات الشهرية مكتملة وسليمة 100% — الشهر جاهز للاعتماد.";
                    BannerAllClear.Visibility = Visibility.Visible;
                    ItemsAttentionAlerts.ItemsSource = null;
                }
                else
                {
                    TxtAttentionHeader.Text = $"🔔 تنبيهات تحتاج انتباهك ({snap.AttentionAlerts.Count} ملاحظة قبل إغلاق الشهر)";
                    BannerAllClear.Visibility = Visibility.Collapsed;
                    ItemsAttentionAlerts.ItemsSource = snap.AttentionAlerts;
                }

                ItemsBranchComparison.ItemsSource = snap.BranchBars;
                ItemsCategoryComparison.ItemsSource = snap.CategoryHighlightBars;
            }
            else
            {
                // واجهة المقيم المركّزة والواضحة
                PanelSupervisorKpis.Visibility = Visibility.Collapsed;
                PanelEvaluatorPersonalBanner.Visibility = Visibility.Visible;
                CardAttentionSection.Visibility = Visibility.Collapsed;
                ColResponsibleUsers.Visibility = Visibility.Collapsed;
                BtnCopyDelayedWhatsApp.Visibility = Visibility.Collapsed;
                CardSideComparison.Visibility = Visibility.Collapsed;
                SplitterDashboardCols.Visibility = Visibility.Collapsed;
                ColSideComparison.MinWidth = 0;
                ColSideComparison.Width = new GridLength(0);
                TxtEvaluatorTableTitle.Text = "📝 قوالب التقييم المسندة لحسابك في هذا الشهر";

                int remainingPersonal = Math.Max(0, snap.TotalRequiredSlots - snap.TotalEvaluatedSlots);
                TxtPersonalAssignedCount.Text = $"{snap.TotalTemplatesCount} قالب";
                TxtPersonalCompletedCount.Text = $"{snap.CompletedTemplatesCount} من {snap.TotalTemplatesCount}";
                TxtPersonalRemainingEmps.Text = $"{remainingPersonal} موظف";

                bool hasIncomplete = snap.EvaluatorRows.Any(r => r.StatusKind != EvaluatorCompletionKind.Completed);
                if (snap.IsMonthLocked)
                {
                    BtnEvaluatorQuickResume.Visibility = Visibility.Collapsed;
                }
                else
                {
                    BtnEvaluatorQuickResume.Visibility = Visibility.Visible;
                    BtnEvaluatorQuickResume.IsEnabled = snap.EvaluatorRows.Count > 0;
                    BtnEvaluatorQuickResume.Content = hasIncomplete
                        ? "▶ إكمال التقييم الآن"
                        : "👁 استعراض تقييماتي المكتملة";
                }
            }

            // شريط التقدم العام وجدول المقيمين
            TxtOverallProgressDetail.Text =
                $"إجمالي رصد الموظفين في القوالب: {snap.TotalEvaluatedSlots} من {snap.TotalRequiredSlots}  (مكتمل: {snap.CompletedTemplatesCount}  |  جزئي: {snap.PartialTemplatesCount}  |  لم يبدأ: {snap.NotStartedTemplatesCount})";
            TxtOverallProgressPercent.Text = $"{snap.OverallEvaluatorCompletionPercent:0.#}%";
            BarOverallEvaluatorProgress.Value = (double)snap.OverallEvaluatorCompletionPercent;

            int delayedTotal = snap.PartialTemplatesCount + snap.NotStartedTemplatesCount;
            BtnFilterAllEvals.Content = $"الكل ({snap.TotalTemplatesCount})";
            BtnFilterDelayedEvals.Content = $"⏳ المتأخرون ({delayedTotal})";
            BtnFilterCompletedEvals.Content = $"✔ المكتملون ({snap.CompletedTemplatesCount})";

            BtnCopyDelayedWhatsApp.IsEnabled = delayedTotal > 0;

            UpdateFilterButtonsVisual();
            ApplyEvaluatorTableFilter();
        }

        private static void ApplyDeltaText(TextBlock target, bool hasPrev, decimal diff, string suffix, string prevLabel)
        {
            if (!hasPrev)
            {
                target.Text = $"لا توجد قراءات في ({prevLabel})";
                target.Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139));
                return;
            }

            decimal rounded = Math.Round(diff, 1, MidpointRounding.AwayFromZero);
            if (rounded > 0m)
            {
                target.Text = $"▲ +{rounded:0.#}{suffix} عن ({prevLabel})";
                target.Foreground = new SolidColorBrush(Color.FromRgb(4, 120, 87));
            }
            else if (rounded < 0m)
            {
                target.Text = $"▼ {rounded:0.#}{suffix} عن ({prevLabel})";
                target.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));
            }
            else
            {
                target.Text = $"▬ مطابق لشهر ({prevLabel})";
                target.Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105));
            }
        }

        private static void ApplyCurrencyDeltaText(TextBlock target, bool hasPrev, decimal diff, string prevLabel)
        {
            if (!hasPrev)
            {
                target.Text = $"لا يوجد صرف مسجل في ({prevLabel})";
                target.Foreground = new SolidColorBrush(Color.FromRgb(146, 64, 14));
                return;
            }

            decimal rounded = Math.Round(diff, 0, MidpointRounding.AwayFromZero);
            if (rounded > 0m)
            {
                target.Text = $"▲ +{rounded:N0} ريال عن ({prevLabel})";
                target.Foreground = new SolidColorBrush(Color.FromRgb(180, 83, 9));
            }
            else if (rounded < 0m)
            {
                target.Text = $"▼ {rounded:N0} ريال عن ({prevLabel})";
                target.Foreground = new SolidColorBrush(Color.FromRgb(4, 120, 87));
            }
            else
            {
                target.Text = $"▬ مطابق لشهر ({prevLabel})";
                target.Foreground = new SolidColorBrush(Color.FromRgb(146, 64, 14));
            }
        }

        private void UpdateFilterButtonsVisual()
        {
            var primary = TryFindResource("PrimaryButton") as Style;
            var secondary = TryFindResource("SecondaryButton") as Style;
            if (primary == null || secondary == null) return;

            BtnFilterAllEvals.Style = _currentFilterMode == EvalFilterMode.All ? primary : secondary;
            BtnFilterDelayedEvals.Style = _currentFilterMode == EvalFilterMode.DelayedOnly ? primary : secondary;
            BtnFilterCompletedEvals.Style = _currentFilterMode == EvalFilterMode.CompletedOnly ? primary : secondary;
        }

        private void ApplyEvaluatorTableFilter()
        {
            if (_snapshot == null) return;

            IEnumerable<EvaluatorProgressRowDto> query = _snapshot.EvaluatorRows;

            query = _currentFilterMode switch
            {
                EvalFilterMode.DelayedOnly => query.Where(r => r.StatusKind != EvaluatorCompletionKind.Completed),
                EvalFilterMode.CompletedOnly => query.Where(r => r.StatusKind == EvaluatorCompletionKind.Completed),
                _ => query
            };

            string search = (TxtSearchEvalRow.Text ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(search))
            {
                query = query.Where(r =>
                    r.EvaluatorName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    r.GroupName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    r.AssignedUsersDisplay.Contains(search, StringComparison.OrdinalIgnoreCase));
            }

            var list = query.ToList();
            for (int i = 0; i < list.Count; i++)
            {
                list[i].RowNumber = i + 1;
            }

            GridEvaluatorProgress.ItemsSource = list;
        }

        private async void PeriodSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            await RefreshDashboardAsync(checkSmartPrior: false);
        }

        private async void BtnRefreshDashboard_Click(object sender, RoutedEventArgs e)
        {
            await RefreshDashboardAsync(checkSmartPrior: false);
        }

        private async void BtnSwitchToPriorMonth_Click(object sender, RoutedEventArgs e)
        {
            if (_snapshot?.SuggestedPriorOpenMonth == null) return;
            int targetY = _snapshot.SuggestedPriorOpenMonth.Year;
            int targetM = _snapshot.SuggestedPriorOpenMonth.Month;

            _isInitializing = true;
            if (CmbDashboardYear.ItemsSource is List<int> years && !years.Contains(targetY))
            {
                years.Add(targetY);
                years.Sort();
                CmbDashboardYear.ItemsSource = null;
                CmbDashboardYear.ItemsSource = years;
            }
            CmbDashboardYear.SelectedItem = targetY;
            CmbDashboardMonth.SelectedValue = targetM;
            _isInitializing = false;

            await RefreshDashboardAsync(checkSmartPrior: false);
        }

        private void BtnFilterAllEvals_Click(object sender, RoutedEventArgs e)
        {
            _currentFilterMode = EvalFilterMode.All;
            UpdateFilterButtonsVisual();
            ApplyEvaluatorTableFilter();
        }

        private void BtnFilterDelayedEvals_Click(object sender, RoutedEventArgs e)
        {
            _currentFilterMode = EvalFilterMode.DelayedOnly;
            UpdateFilterButtonsVisual();
            ApplyEvaluatorTableFilter();
        }

        private void BtnFilterCompletedEvals_Click(object sender, RoutedEventArgs e)
        {
            _currentFilterMode = EvalFilterMode.CompletedOnly;
            UpdateFilterButtonsVisual();
            ApplyEvaluatorTableFilter();
        }

        private void TxtSearchEvalRow_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (TxtSearchEvalPlaceholder != null)
            {
                TxtSearchEvalPlaceholder.Visibility = string.IsNullOrEmpty(TxtSearchEvalRow.Text)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
            ApplyEvaluatorTableFilter();
        }

        private void BtnCopyDelayedWhatsApp_Click(object sender, RoutedEventArgs e)
        {
            if (_snapshot == null) return;

            string text = HomeDashboardService.BuildWhatsAppDelayedReminderText(_snapshot);
            if (string.IsNullOrWhiteSpace(text))
            {
                MessageBox.Show("جميع المقيمين مكتملون في هذا الشهر ✔ — لا يوجد متأخرون لنسخهم.", "مكتمل", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                Clipboard.SetText(text);
                int delayedCount = _snapshot.PartialTemplatesCount + _snapshot.NotStartedTemplatesCount;
                TxtCopyDelayedFeedback.Text = $"✔ تم نسخ رسالة تذكير لـ ({delayedCount}) مقيم إلى الحافظة — جاهزة للصق في واتساب!";
                TxtCopyDelayedFeedback.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"تعذر النسخ إلى الحافظة:\n{ex.Message}", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void NavigateFromDashboard(DashboardNavigationRequest request)
        {
            if (Window.GetWindow(this) is MainWindow mainWin)
            {
                mainWin.NavigateWithRequest(request);
            }
        }

        private void OpenEvaluatorRowInScoreEntry(EvaluatorProgressRowDto row)
        {
            if (_snapshot == null) return;

            NavigateFromDashboard(new DashboardNavigationRequest
            {
                TargetModuleCode = "ScoreEntry",
                Year = _snapshot.Year,
                Month = _snapshot.Month,
                EvaluatorId = row.EvaluatorID,
                TemplateId = row.TemplateID,
                RecordId = row.RecordID,
                JumpToFirstMissingEmployee = row.StatusKind != EvaluatorCompletionKind.Completed && !_snapshot.IsMonthLocked
            });
        }

        private void BtnEvaluatorQuickResume_Click(object sender, RoutedEventArgs e)
        {
            if (_snapshot == null || _snapshot.EvaluatorRows.Count == 0) return;

            var targetRow = _snapshot.EvaluatorRows.FirstOrDefault(r => r.StatusKind != EvaluatorCompletionKind.Completed)
                            ?? _snapshot.EvaluatorRows[0];

            OpenEvaluatorRowInScoreEntry(targetRow);
        }

        private void GridEvaluatorProgress_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (GridEvaluatorProgress.SelectedItem is EvaluatorProgressRowDto row)
            {
                OpenEvaluatorRowInScoreEntry(row);
            }
        }

        private void BtnRowOpenScoreEntry_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is EvaluatorProgressRowDto row)
            {
                OpenEvaluatorRowInScoreEntry(row);
            }
        }

        private void BtnRowOpenBalancing_Click(object sender, RoutedEventArgs e)
        {
            if (_snapshot == null) return;
            if (sender is Button btn && btn.DataContext is EvaluatorProgressRowDto row && row.CanOpenBalancing)
            {
                NavigateFromDashboard(new DashboardNavigationRequest
                {
                    TargetModuleCode = "ScoreBalancing",
                    Year = _snapshot.Year,
                    Month = _snapshot.Month,
                    EvaluatorId = row.EvaluatorID,
                    RecordId = row.RecordID
                });
            }
        }

        private void BtnAlertAction_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is DashboardAttentionAlertDto alert)
            {
                NavigateFromDashboard(alert.NavigationTarget);
            }
        }
    }
}
