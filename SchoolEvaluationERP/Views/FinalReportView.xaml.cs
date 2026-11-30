using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using SchoolEvaluationERP.Models;
using SchoolEvaluationERP.Services;

namespace SchoolEvaluationERP.Views
{
    public partial class FinalReportView : UserControl
    {
        private readonly FinalReportService _reportService = new();
        private readonly AnnualPerformanceReportService _annualService = new();
        private readonly MasterDataService _masterService = new();
        private readonly MonthlyPeriodConfigService _periodService = new();

        private MonthlyFinalReportSummary? _fullMonthReport;
        private MonthlyFinalReportSummary? _currentReport;
        private bool _isInitializing;
        private int _reportLoadVersion;
        private DashboardNavigationRequest? _pendingNavRequest;

        // متغيرات التبويب الثاني: التقييم السنوي ومتوسط الأداء
        private AnnualPerformanceReportSummary? _fullAnnualSummary;
        private AnnualPerformanceReportSummary? _currentAnnualReport;
        private AnnualColumnMode _annualColumnMode = AnnualColumnMode.EvaluatorGroups;
        private string _annualSortKey = "SORT_ANNUAL_AVG";
        private ListSortDirection _annualSortDirection = ListSortDirection.Descending;
        private readonly List<SelectableAnnualCategoryItem> _annualCategoryItems = new();
        private bool _isUpdatingAnnualCategories;
        private bool _isAnnualInitializing;
        private bool _hasLoadedAnnualOnce;
        private int _annualLoadVersion;

        private sealed class SelectableAnnualCategoryItem : INotifyPropertyChanged
        {
            private bool _isSelected = true;

            public int CategoryID { get; set; }
            public string DisplayText { get; set; } = string.Empty;
            public Action? OnSelectionChanged { get; set; }

            public bool IsSelected
            {
                get => _isSelected;
                set
                {
                    if (_isSelected == value) return;
                    _isSelected = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
                    OnSelectionChanged?.Invoke();
                }
            }

            public event PropertyChangedEventHandler? PropertyChanged;
        }

        public FinalReportView(DashboardNavigationRequest? navRequest = null)
        {
            _pendingNavRequest = navRequest;
            _isInitializing = true;
            _isAnnualInitializing = true;
            InitializeComponent();
            _isInitializing = false;
            _isAnnualInitializing = false;

            Loaded += async (_, _) =>
            {
                await InitializeFiltersAndSettingsAsync();
                await RefreshReportAsync();
            };
        }

        private async Task InitializeFiltersAndSettingsAsync()
        {
            _isInitializing = true;
            _isAnnualInitializing = true;

            int currentYear = DateTime.Now.Year;
            int targetYear = _pendingNavRequest?.Year > 0 ? _pendingNavRequest.Year : currentYear;
            int targetMonth = _pendingNavRequest?.Month is >= 1 and <= 12 ? _pendingNavRequest.Month : DateTime.Now.Month;

            var years = await _annualService.GetAvailableReportYearsAsync();
            if (!years.Contains(targetYear))
            {
                years.Add(targetYear);
                years.Sort();
            }

            CmbYear.ItemsSource = years;
            CmbYear.SelectedItem = targetYear;

            var months = MonthOptionItem.GetAllMonths();
            CmbMonth.ItemsSource = months;
            CmbMonth.SelectedValue = targetMonth;

            // تهيئة قوائم الفترة السنوية (الافتراضي: من شهر 1 إلى شهر 12 للسنة المختارة)
            CmbAnnualFromYear.ItemsSource = years.ToList();
            CmbAnnualToYear.ItemsSource = years.ToList();
            CmbAnnualFromMonth.ItemsSource = MonthOptionItem.GetAllMonths();
            CmbAnnualToMonth.ItemsSource = MonthOptionItem.GetAllMonths();

            CmbAnnualFromYear.SelectedItem = targetYear;
            CmbAnnualFromMonth.SelectedValue = 1;
            CmbAnnualToYear.SelectedItem = targetYear;
            CmbAnnualToMonth.SelectedValue = 12;

            var branches = await _masterService.GetBranchesAsync();
            var branchOptions = new List<FilterOptionItem> { new() { Value = null, DisplayText = "جميع الفروع" } };
            foreach (var b in branches)
            {
                branchOptions.Add(new FilterOptionItem { Value = b.BranchID, DisplayText = b.BranchName });
            }
            CmbBranch.ItemsSource = branchOptions;
            CmbBranch.SelectedIndex = 0;

            CmbAnnualBranch.ItemsSource = branchOptions.ToList();
            CmbAnnualBranch.SelectedIndex = 0;

            var categories = await _masterService.GetCategoriesAsync();
            var catOptions = new List<FilterOptionItem> { new() { Value = null, DisplayText = "جميع الفئات" } };
            foreach (var c in categories)
            {
                catOptions.Add(new FilterOptionItem { Value = c.CategoryID, DisplayText = c.DisplayFullName });
            }
            CmbCategory.ItemsSource = catOptions;
            CmbCategory.SelectedIndex = 0;

            _isUpdatingAnnualCategories = true;
            _annualCategoryItems.Clear();
            foreach (var c in categories)
            {
                _annualCategoryItems.Add(new SelectableAnnualCategoryItem
                {
                    CategoryID = c.CategoryID,
                    DisplayText = c.DisplayFullName,
                    IsSelected = true,
                    OnSelectionChanged = OnSingleAnnualCategoryToggled
                });
            }
            ItemsAnnualCategories.ItemsSource = null;
            ItemsAnnualCategories.ItemsSource = _annualCategoryItems;
            ChkAnnualSelectAllCategories.IsChecked = true;
            UpdateAnnualCategoryDropdownText();
            _isUpdatingAnnualCategories = false;

            TxtDebitAccount.Text = AppConfigService.DefaultDebitAccountName;
            ChkRoundTo50.IsChecked = AppConfigService.RoundToNearest50;
            if (_pendingNavRequest?.OpenOnlyIncompleteFilter == true)
            {
                ChkOnlyIncomplete.IsChecked = true;
            }

            UpdateAnnualModeButtonsVisual();

            _pendingNavRequest = null;
            _isInitializing = false;
            _isAnnualInitializing = false;
        }

        private async void MainFinalReportTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!ReferenceEquals(e.Source, MainFinalReportTabs))
                return;

            if (ReferenceEquals(MainFinalReportTabs.SelectedItem, TabAnnualReport) && !_hasLoadedAnnualOnce && IsLoaded)
            {
                _hasLoadedAnnualOnce = true;
                await RefreshAnnualReportFromDbAsync();
            }
        }

        // =====================================================================
        // التبويب الأول: التقرير الشهري والحوافز
        // =====================================================================
        private async Task RefreshReportAsync()
        {
            if (_isInitializing || !IsLoaded) return;
            if (CmbYear.SelectedItem is not int year || CmbMonth.SelectedValue is not int month)
                return;

            int loadVersion = ++_reportLoadVersion;
            string debitTitle = string.IsNullOrWhiteSpace(TxtDebitAccount.Text)
                ? AppConfigService.DefaultDebitAccountName
                : TxtDebitAccount.Text.Trim();

            bool round50 = ChkRoundTo50.IsChecked == true;

            var fullLoaded = await _reportService.GenerateMonthlyReportAsync(
                year,
                month,
                debitTitle,
                AppConfigService.DefaultMaxIncentiveAmount,
                AppConfigService.DefaultMinIncentiveAmount,
                round50,
                filterBranchId: null,
                filterCategoryId: null,
                searchQuery: "",
                onlyDeservingIncentive: false,
                ignoreLockedSnapshot: false,
                onlyIncompleteEvaluations: false);

            if (loadVersion != _reportLoadVersion)
                return;

            _fullMonthReport = fullLoaded;
            ApplyLocalFiltersToLoadedReport();
        }

        private void ApplyLocalFiltersToLoadedReport()
        {
            if (_isInitializing || !IsLoaded || _fullMonthReport == null)
                return;

            string debitTitle = string.IsNullOrWhiteSpace(TxtDebitAccount.Text)
                ? AppConfigService.DefaultDebitAccountName
                : TxtDebitAccount.Text.Trim();

            bool onlyDeserving = ChkOnlyDeserving.IsChecked == true;
            bool onlyIncomplete = ChkOnlyIncomplete.IsChecked == true;
            int? branchId = (CmbBranch.SelectedItem as FilterOptionItem)?.Value;
            int? categoryId = (CmbCategory.SelectedItem as FilterOptionItem)?.Value;
            string search = TxtSearchEmployee.Text.Trim();

            _currentReport = FinalReportService.FilterReportInMemory(
                _fullMonthReport,
                branchId,
                categoryId,
                search,
                onlyDeserving,
                onlyIncomplete,
                debitTitle);

            GridAccountingJournal.ItemsSource = null;
            GridAccountingJournal.ItemsSource = _currentReport.Rows;
            GridDetailedBreakdown.ItemsSource = null;
            GridDetailedBreakdown.ItemsSource = _currentReport.Rows;

            TxtKpiTotalEmployees.Text = $"{_currentReport.TotalEmployeesCount} موظف";
            TxtKpiDeservingCount.Text = $"{_currentReport.DeservingEmployeesCount} مستحق";
            TxtKpiAverageScore.Text = $"{_currentReport.OverallAverageScore:0.##} %";
            TxtKpiTotalPayout.Text = $"{_currentReport.TotalIncentivePayout:N0} ريال";

            UpdateReportLockVisualState();
        }

        private void UpdateReportLockVisualState()
        {
            if (_currentReport == null) return;

            bool isLocked = _currentReport.IsMonthLocked;
            bool isAdmin = AuthService.CurrentSession?.IsAdmin == true;

            TxtReportPeriodStatus.Text = string.IsNullOrWhiteSpace(_currentReport.EffectiveConfigPeriodLabel)
                ? "حالة الفترة: مفتوح للاحتساب"
                : _currentReport.EffectiveConfigPeriodLabel;

            if (isLocked)
            {
                BadgeReportPeriodStatus.Background = new SolidColorBrush(Color.FromRgb(254, 242, 242));
                BadgeReportPeriodStatus.BorderBrush = new SolidColorBrush(Color.FromRgb(254, 202, 202));
                TxtReportPeriodStatus.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));
            }
            else
            {
                BadgeReportPeriodStatus.Background = new SolidColorBrush(Color.FromRgb(239, 246, 255));
                BadgeReportPeriodStatus.BorderBrush = new SolidColorBrush(Color.FromRgb(191, 219, 254));
                TxtReportPeriodStatus.Foreground = new SolidColorBrush(Color.FromRgb(30, 64, 175));
            }

            BtnLockMonth.Visibility = (!isLocked && isAdmin) ? Visibility.Visible : Visibility.Collapsed;
            BtnUnlockMonth.Visibility = (isLocked && isAdmin) ? Visibility.Visible : Visibility.Collapsed;
            BtnRebuildMonthConfig.Visibility = (!isLocked && isAdmin) ? Visibility.Visible : Visibility.Collapsed;

            TxtDebitAccount.IsReadOnly = isLocked;
            ChkRoundTo50.IsEnabled = !isLocked;
        }

        private async void BtnLockMonth_Click(object sender, RoutedEventArgs e)
        {
            if (AuthService.CurrentSession?.IsAdmin != true)
            {
                MessageBox.Show(
                    "عذراً، اعتماد وإغلاق الشهر المالي نهائياً متاح لصلاحية (مدير النظام العام - Admin) فقط.",
                    "تنبيه صلاحيات",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            if (CmbYear.SelectedItem is not int year || CmbMonth.SelectedValue is not int month)
                return;

            string mName = IncentiveCalculatorService.GetArabicMonthName(month);
            string debitTitle = string.IsNullOrWhiteSpace(TxtDebitAccount.Text)
                ? AppConfigService.DefaultDebitAccountName
                : TxtDebitAccount.Text.Trim();
            bool round50 = ChkRoundTo50.IsChecked == true;

            MonthlyFinalReportSummary fullCheckReport;
            BtnLockMonth.IsEnabled = false;
            try
            {
                fullCheckReport = await _reportService.GenerateMonthlyReportAsync(
                    year,
                    month,
                    debitTitle,
                    AppConfigService.DefaultMaxIncentiveAmount,
                    AppConfigService.DefaultMinIncentiveAmount,
                    round50,
                    filterBranchId: null,
                    filterCategoryId: null,
                    searchQuery: "",
                    onlyDeservingIncentive: false,
                    ignoreLockedSnapshot: true,
                    onlyIncompleteEvaluations: false);
            }
            finally
            {
                BtnLockMonth.IsEnabled = true;
            }

            if (fullCheckReport.Rows.Count == 0)
            {
                MessageBox.Show("لا توجد بيانات موظفين في هذا الشهر لاعتمادها وإغلاقها.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var incompleteRows = fullCheckReport.Rows.Where(r => !r.IsAllEvaluatorsCompleted).ToList();
            MessageBoxResult confirm;

            if (incompleteRows.Count > 0)
            {
                var sampleNames = incompleteRows
                    .Take(5)
                    .Select(r => $"• {r.EvaluationName} ({r.CategoryName})")
                    .ToList();
                if (incompleteRows.Count > 5)
                {
                    sampleNames.Add($"• ... و ({incompleteRows.Count - 5}) موظفين آخرين غير مكتملين");
                }

                confirm = MessageBox.Show(
                    $"⚠ تحذير هام قبل الإغلاق النهائي لشهر ({mName} {year} م):\n\n" +
                    $"يوجد ({incompleteRows.Count}) موظف من أصل ({fullCheckReport.Rows.Count}) حالتهم (غير مكتمل ⚠) ولم تكتمل تقييماتهم من جميع المقيمين بعد:\n" +
                    string.Join("\n", sampleNames) + "\n\n" +
                    "• يمكنك الضغط على (لا) ثم تفعيل خيار «إظهار الموظفين غير المكتملين فقط ⚠» لمراجعتهم وإكمال درجاتهم أولاً.\n" +
                    "• إذا ضغطت (نعم)، سيتم اعتماد وتجميد الشهر فوراً بالدرجات الحالية الناقصة ولن يُسمح بالتعديل إلا بعد فك الإغلاق.\n\n" +
                    "هل أنت متأكد من المتابعة وإغلاق الشهر رغم وجود موظفين غير مكتملين؟",
                    "⚠ تحذير: يوجد موظفون غير مكتملين",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning,
                    MessageBoxResult.No);
            }
            else
            {
                confirm = MessageBox.Show(
                    $"✔ جميع الموظفين ({fullCheckReport.Rows.Count} موظف) مكتملو التقييم في شهر ({mName} {year} م).\n\n" +
                    $"هل أنت متأكد من اعتماد وإغلاق شهر ({mName} {year} م) نهائياً؟\n" +
                    "• سيتم حفظ وتجميد نسخة كاملة من القيد المحاسبي ودرجات وحوافز هذا الشهر.\n" +
                    "• لن يتأثر هذا الشهر بأي تعديلات لاحقة في المقيمين أو الفئات أو الموظفين.\n" +
                    "• سيُمنع تعديل درجات أو حوافز هذا الشهر ما لم يقم مدير النظام بفك الإغلاق.",
                    "تأكيد اعتماد وإغلاق الشهر المالي",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
            }

            if (confirm != MessageBoxResult.Yes) return;

            BtnLockMonth.IsEnabled = false;
            await MainWindow.ShowGlobalBusyAsync(
                $"جاري اعتماد وإغلاق شهر ({mName} {year} م) نهائياً...",
                "يتم تجميد القيد المحاسبي وحفظ النسخة الاحتياطية الأرشيفية على السيرفر...");
            (bool ok, string msg) lockRes;
            try
            {
                lockRes = await _reportService.LockMonthReportAsync(
                    year,
                    month,
                    debitTitle,
                    AppConfigService.DefaultMaxIncentiveAmount,
                    AppConfigService.DefaultMinIncentiveAmount,
                    round50);
            }
            finally
            {
                MainWindow.HideGlobalBusy();
                BtnLockMonth.IsEnabled = true;
            }
            var (ok, msg) = lockRes;

            MessageBox.Show(msg, ok ? "تم اعتماد وإغلاق الشهر" : "تنبيه", MessageBoxButton.OK,
                ok ? MessageBoxImage.Information : MessageBoxImage.Warning);

            if (ok)
            {
                _hasLoadedAnnualOnce = false;
                await RefreshReportAsync();
            }
        }

        private async void BtnUnlockMonth_Click(object sender, RoutedEventArgs e)
        {
            if (CmbYear.SelectedItem is not int year || CmbMonth.SelectedValue is not int month)
                return;

            string mName = IncentiveCalculatorService.GetArabicMonthName(month);
            var confirm = MessageBox.Show(
                $"هل تريد فك إغلاق شهر ({mName} {year} م)؟\nسيعود التقرير للاحتساب الحي وفق أساسيات الشهر وسيُسمح بالتعديل مجدداً.",
                "تأكيد فك إغلاق الشهر",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes) return;

            BtnUnlockMonth.IsEnabled = false;
            var (ok, msg) = await _reportService.UnlockMonthReportAsync(year, month);
            BtnUnlockMonth.IsEnabled = true;

            MessageBox.Show(msg, ok ? "تم فك إغلاق الشهر" : "تنبيه", MessageBoxButton.OK,
                ok ? MessageBoxImage.Information : MessageBoxImage.Warning);

            if (ok)
            {
                _hasLoadedAnnualOnce = false;
                await RefreshReportAsync();
            }
        }

        private async void BtnRebuildMonthConfig_Click(object sender, RoutedEventArgs e)
        {
            if (AuthService.CurrentSession?.IsAdmin != true)
            {
                MessageBox.Show(
                    "عذراً، استرجاع أساسيات الشهر أداة إدارية متاحة لصلاحية (مدير النظام العام - Admin) فقط.",
                    "تنبيه صلاحيات",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            if (CmbYear.SelectedItem is not int year || CmbMonth.SelectedValue is not int month)
                return;

            string mName = IncentiveCalculatorService.GetArabicMonthName(month);
            var confirm = MessageBox.Show(
                $"ستقوم هذه الأداة باسترجاع وبناء أوزان الفئات وإسناد الموظفين لشهر ({mName} {year} م) من التقييمات الشهرية المحفوظة فيه وإعادة احتساب التقرير فوراً.\n\n" +
                "(ممتاز لإنقاذ أشهر 7 و 8 و 9 وإعادة قيودها كما كانت قبل تعديلات شهر 10).\n\nهل تريد المتابعة؟",
                "استرجاع أساسيات الشهر من التقييمات المحفوظة",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            BtnRebuildMonthConfig.IsEnabled = false;
            var (ok, msg) = await _periodService.RebuildMonthConfigFromSavedEvaluationsAsync(year, month);
            BtnRebuildMonthConfig.IsEnabled = true;

            MessageBox.Show(msg, ok ? "تم استرجاع أساسيات الشهر" : "تنبيه", MessageBoxButton.OK,
                ok ? MessageBoxImage.Information : MessageBoxImage.Warning);

            if (ok) await RefreshReportAsync();
        }

        private async void BtnCalculateReport_Click(object sender, RoutedEventArgs e)
        {
            await RefreshReportAsync();
        }

        private async void Period_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            await RefreshReportAsync();
        }

        private async void ChkRoundTo50_Changed(object sender, RoutedEventArgs e)
        {
            await RefreshReportAsync();
        }

        private void Filter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ApplyLocalFiltersToLoadedReport();
        }

        private void TxtSearchEmployee_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyLocalFiltersToLoadedReport();
        }

        private void TxtDebitAccount_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyLocalFiltersToLoadedReport();
        }

        private void ChkOption_Changed(object sender, RoutedEventArgs e)
        {
            ApplyLocalFiltersToLoadedReport();
        }

        private async void BtnExportExcel_Click(object sender, RoutedEventArgs e)
        {
            await RefreshReportAsync();
            if (_currentReport == null || _currentReport.Rows.Count == 0)
            {
                MessageBox.Show("لا توجد بيانات في التقرير لتصديرها.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string monthName = IncentiveCalculatorService.GetArabicMonthName(_currentReport.Month);
            var sfd = new SaveFileDialog
            {
                Title = "تصدير القيد المحاسبي والتقرير الشهري إلى Excel",
                Filter = "Excel Workbook (*.xlsx)|*.xlsx",
                FileName = $"القيد_المحاسبي_وتقرير_الحوافز_{monthName}_{_currentReport.Year}.xlsx"
            };

            if (sfd.ShowDialog() == true)
            {
                await MainWindow.ShowGlobalBusyAsync(
                    "جاري تصدير القيد المحاسبي والتقرير الشهري إلى Excel...",
                    "يرجى الانتظار بينما يتم إنشاء وتنسيق ورقة القيد المحاسبي وورقة تفاصيل الأداء...");
                try
                {
                    var reportSnap = _currentReport;
                    string outPath = sfd.FileName;
                    await Task.Run(() => _reportService.ExportMonthlyReportToExcel(reportSnap, outPath));
                    MainWindow.HideGlobalBusy();

                    var openNow = MessageBox.Show(
                        $"تم تصدير ملف الإكسل (ورقة القيد المحاسبي + ورقة تفاصيل التقييم الشهري) بنجاح في المسار:\n{sfd.FileName}\n\nهل تريد فتح ملف الإكسل الآن؟",
                        "تم التصدير إلى Excel",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Information);

                    if (openNow == MessageBoxResult.Yes)
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = sfd.FileName,
                            UseShellExecute = true
                        });
                    }
                }
                catch (Exception ex)
                {
                    MainWindow.HideGlobalBusy();
                    MessageBox.Show($"حدث خطأ أثناء تصدير ملف الإكسل:\n{ex.Message}", "خطأ تصدير", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private async void BtnExportPdf_Click(object sender, RoutedEventArgs e)
        {
            await RefreshReportAsync();
            if (_currentReport == null || _currentReport.Rows.Count == 0)
            {
                MessageBox.Show("لا توجد بيانات في التقرير لطباعتها.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string monthName = IncentiveCalculatorService.GetArabicMonthName(_currentReport.Month);
            var sfd = new SaveFileDialog
            {
                Title = "تصدير وطباعة كشف القيد المحاسبي والحوافز بحجم A4",
                Filter = "PDF Document (*.pdf)|*.pdf",
                FileName = $"كشف_صرف_الحوافز_والقيد_{monthName}_{_currentReport.Year}.pdf"
            };

            if (sfd.ShowDialog() == true)
            {
                await MainWindow.ShowGlobalBusyAsync(
                    "جاري تجهيز الكشف الرسمي للحوافز بصيغة PDF...",
                    "يرجى الانتظار بينما يتم تنسيق صفحات التقرير للطباعة بحجم A4...");
                try
                {
                    var reportSnap = _currentReport;
                    string outPath = sfd.FileName;
                    await Task.Run(() => _reportService.ExportMonthlyReportToPdf(reportSnap, outPath));
                    MainWindow.HideGlobalBusy();

                    var openNow = MessageBox.Show(
                        $"تم توليد كشف الـ PDF الرسمي بحجم A4 بنجاح في المسار:\n{sfd.FileName}\n\nهل تريد فتح الملف الآن لمعاينته وطباعته؟",
                        "تم توليد كشف PDF",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Information);

                    if (openNow == MessageBoxResult.Yes)
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = sfd.FileName,
                            UseShellExecute = true
                        });
                    }
                }
                catch (Exception ex)
                {
                    MainWindow.HideGlobalBusy();
                    MessageBox.Show($"حدث خطأ أثناء توليد ملف الـ PDF:\n{ex.Message}", "خطأ طباعة", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        // =====================================================================
        // التبويب الثاني: التقييم السنوي ومتوسط الأداء عبر الأشهر
        // =====================================================================
        private void UpdateAnnualModeButtonsVisual()
        {
            var primary = TryFindResource("PrimaryButton") as Style;
            var secondary = TryFindResource("SecondaryButton") as Style;
            if (primary == null || secondary == null) return;

            BtnAnnualModeGroups.Style = _annualColumnMode == AnnualColumnMode.EvaluatorGroups ? primary : secondary;
            BtnAnnualModeEvaluators.Style = _annualColumnMode == AnnualColumnMode.IndividualEvaluators ? primary : secondary;
        }

        private async Task RefreshAnnualReportFromDbAsync()
        {
            if (_isAnnualInitializing || !IsLoaded) return;
            if (CmbAnnualFromYear.SelectedItem is not int fromYear ||
                CmbAnnualFromMonth.SelectedValue is not int fromMonth ||
                CmbAnnualToYear.SelectedItem is not int toYear ||
                CmbAnnualToMonth.SelectedValue is not int toMonth)
            {
                return;
            }

            int reqVer = ++_annualLoadVersion;
            bool closedOnly = ChkAnnualClosedOnly.IsChecked == true;
            bool round50 = ChkRoundTo50.IsChecked == true;

            BtnCalculateAnnualReport.IsEnabled = false;
            await MainWindow.ShowGlobalBusyAsync(
                "جاري احتساب متوسط الأداء السنوي للموظفين...",
                "يتم تجميع درجات المقيمين والتقارير المعتمدة عبر أشهر الفترة المحددة...");

            AnnualPerformanceReportSummary loaded;
            try
            {
                loaded = await Task.Run(() => _annualService.LoadFullPeriodSummaryAsync(
                    fromYear,
                    fromMonth,
                    toYear,
                    toMonth,
                    closedOnly,
                    round50));
            }
            catch (Exception ex)
            {
                MainWindow.HideGlobalBusy();
                BtnCalculateAnnualReport.IsEnabled = true;
                MessageBox.Show($"تعذر احتساب التقرير السنوي:\n{ex.Message}", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            finally
            {
                MainWindow.HideGlobalBusy();
                BtnCalculateAnnualReport.IsEnabled = true;
            }

            if (reqVer != _annualLoadVersion)
                return;

            _fullAnnualSummary = loaded;
            ApplyAnnualLocalFiltersAndRebuildGrid();
        }

        private void ApplyAnnualLocalFiltersAndRebuildGrid()
        {
            if (_isAnnualInitializing || !IsLoaded || _fullAnnualSummary == null)
                return;

            int? branchId = (CmbAnnualBranch.SelectedItem as FilterOptionItem)?.Value;
            HashSet<int>? selectedCategoryIds = null;
            if (_annualCategoryItems.Count > 0 && !_annualCategoryItems.All(x => x.IsSelected))
            {
                selectedCategoryIds = _annualCategoryItems
                    .Where(x => x.IsSelected)
                    .Select(x => x.CategoryID)
                    .ToHashSet();
            }

            string search = TxtAnnualSearchEmployee.Text.Trim();
            bool includeDiscontinued = ChkAnnualIncludeDiscontinued.IsChecked == true;

            _currentAnnualReport = AnnualPerformanceReportService.FilterAnnualSummaryInMemory(
                _fullAnnualSummary,
                branchId,
                selectedCategoryIds,
                search,
                includeDiscontinued,
                _annualColumnMode);

            TxtAnnualKpiTotalEmps.Text = $"{_currentAnnualReport.TotalEvaluatedEmployees} موظف";
            TxtAnnualKpiSchoolAvg.Text = $"{_currentAnnualReport.SchoolOverallAnnualAverage:0.##} %";
            TxtAnnualTierExcellent.Text = $"{_currentAnnualReport.ExcellentCount} موظف";
            TxtAnnualTierVeryGood.Text = $"{_currentAnnualReport.VeryGoodCount} موظف";
            TxtAnnualTierAcceptable.Text = $"{_currentAnnualReport.AcceptableCount} موظف";
            TxtAnnualTierWeak.Text = $"{_currentAnnualReport.WeakCount} موظف";
            TxtAnnualKpiTotalIncentives.Text = $"{_currentAnnualReport.TotalAnnualIncentivesPayout:N0} ريال";

            if (_currentAnnualReport.ActiveMonthsInPeriod.Count == 0)
            {
                TxtAnnualPeriodInfo.Text =
                    $"⚠ لا توجد أشهر مكتملة أو معتمدة ضمن الفترة ({_currentAnnualReport.PeriodRangeTitle}) وفق الخيارات المحددة.";
            }
            else
            {
                string monthsNames = string.Join(" ، ", _currentAnnualReport.ActiveMonthsInPeriod.Select(m => m.ShortTitle));
                TxtAnnualPeriodInfo.Text =
                    $"📅 الفترة: {_currentAnnualReport.PeriodRangeTitle}   |   الأشهر المحتسبة ({_currentAnnualReport.ActiveMonthsInPeriod.Count}): [{monthsNames}]   |   انقر مرتين على أي موظف لعرض تطوره الشهري وطباعة بطاقته.";
            }

            RebuildAnnualDataGridColumns(_currentAnnualReport);
            _currentAnnualReport.Rows = SortAnnualRows(_currentAnnualReport.Rows, _annualSortKey, _annualSortDirection);
            GridAnnualReport.ItemsSource = null;
            GridAnnualReport.ItemsSource = _currentAnnualReport.Rows;
            SyncAnnualSortColumnIndicator();
        }

        private void RebuildAnnualDataGridColumns(AnnualPerformanceReportSummary report)
        {
            GridAnnualReport.Columns.Clear();
            var wrapStyle = TryFindResource("WrappingCellTextStyle") as Style;

            var centerBoldStyle = new Style(typeof(TextBlock));
            centerBoldStyle.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Center));
            centerBoldStyle.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
            centerBoldStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold));

            // 1. م (مثبت 1)
            GridAnnualReport.Columns.Add(new DataGridTextColumn
            {
                Header = "م",
                Binding = new Binding(nameof(AnnualEmployeeRowDto.RowNumber)),
                ElementStyle = centerBoldStyle,
                Width = 46,
                MinWidth = 42,
                SortMemberPath = "SORT_ROW"
            });

            // 2. اسم الموظف (مثبت 2 عند التمرير الأفقي)
            GridAnnualReport.Columns.Add(new DataGridTextColumn
            {
                Header = "اسم الموظف (مثبت)",
                Binding = new Binding(nameof(AnnualEmployeeRowDto.EvaluationName)),
                ElementStyle = wrapStyle,
                Width = 195,
                MinWidth = 175,
                SortMemberPath = "SORT_NAME"
            });

            // 3. الفرع
            GridAnnualReport.Columns.Add(new DataGridTextColumn
            {
                Header = "الفرع",
                Binding = new Binding(nameof(AnnualEmployeeRowDto.BranchName)),
                ElementStyle = wrapStyle,
                Width = 85,
                MinWidth = 75,
                SortMemberPath = "SORT_BRANCH"
            });

            // 4. الفئة
            GridAnnualReport.Columns.Add(new DataGridTextColumn
            {
                Header = "الفئة",
                Binding = new Binding(nameof(AnnualEmployeeRowDto.CategoryName)),
                ElementStyle = wrapStyle,
                Width = 110,
                MinWidth = 95,
                SortMemberPath = "SORT_CATEGORY"
            });

            // 5. الوظيفة ونوعها
            GridAnnualReport.Columns.Add(new DataGridTextColumn
            {
                Header = "الوظيفة ونوعها",
                Binding = new Binding(nameof(AnnualEmployeeRowDto.FullJobDisplay)),
                ElementStyle = wrapStyle,
                Width = 140,
                MinWidth = 120,
                SortMemberPath = "SORT_JOB"
            });

            // 6. الأشهر المقيّمة (مع تلميح يعرض كل شهر ودرجته عند تمرير الفأرة)
            var monthsCol = new DataGridTemplateColumn
            {
                Header = "الأشهر المقيّمة",
                Width = 96,
                MinWidth = 86,
                SortMemberPath = "SORT_MONTHS"
            };
            var monthsCellFactory = new FrameworkElementFactory(typeof(Border));
            monthsCellFactory.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(241, 245, 249)));
            monthsCellFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            monthsCellFactory.SetValue(Border.PaddingProperty, new Thickness(7, 2, 7, 2));
            monthsCellFactory.SetValue(Border.MarginProperty, new Thickness(4, 2, 4, 2));
            monthsCellFactory.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            monthsCellFactory.SetValue(Border.VerticalAlignmentProperty, VerticalAlignment.Center);
            monthsCellFactory.SetBinding(Border.ToolTipProperty, new Binding(nameof(AnnualEmployeeRowDto.EvaluatedMonthsTooltip)));

            var monthsTxtFactory = new FrameworkElementFactory(typeof(TextBlock));
            monthsTxtFactory.SetBinding(TextBlock.TextProperty, new Binding(nameof(AnnualEmployeeRowDto.EvaluatedMonthsDisplay)));
            monthsTxtFactory.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            monthsTxtFactory.SetValue(TextBlock.FontSizeProperty, 11.5);
            monthsTxtFactory.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(30, 41, 59)));
            monthsCellFactory.AppendChild(monthsTxtFactory);
            monthsCol.CellTemplate = new DataTemplate { VisualTree = monthsCellFactory };
            GridAnnualReport.Columns.Add(monthsCol);

            // 7..N: الأعمدة الديناميكية (مجموعات المقيمين أو أسماء المقيمين الأفراد)
            var evalScoreStyle = new Style(typeof(TextBlock));
            evalScoreStyle.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Center));
            evalScoreStyle.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
            evalScoreStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));
            evalScoreStyle.Setters.Add(new Setter(TextBlock.FontSizeProperty, 12.5));
            evalScoreStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(30, 64, 175))));

            foreach (var dynCol in report.VisibleDynamicColumns)
            {
                var hdrStack = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = $"{dynCol.HeaderTitle} {dynCol.SubHeaderTitle} — اضغط لفرز الموظفين حسب هذا العمود"
                };
                hdrStack.Children.Add(new TextBlock
                {
                    Text = dynCol.HeaderTitle,
                    FontSize = 12,
                    FontWeight = FontWeights.Bold,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 145
                });
                if (!string.IsNullOrWhiteSpace(dynCol.SubHeaderTitle))
                {
                    hdrStack.Children.Add(new TextBlock
                    {
                        Text = dynCol.SubHeaderTitle,
                        FontSize = 10.5,
                        Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                        TextAlignment = TextAlignment.Center,
                        TextWrapping = TextWrapping.Wrap,
                        MaxWidth = 145
                    });
                }

                GridAnnualReport.Columns.Add(new DataGridTextColumn
                {
                    Header = hdrStack,
                    Binding = new Binding($"[{dynCol.ColumnKey}]"),
                    ElementStyle = evalScoreStyle,
                    Width = 130,
                    MinWidth = 115,
                    SortMemberPath = $"DYN:{dynCol.ColumnKey}"
                });
            }

            // N+1: متوسط الأداء السنوي %
            var avgCol = new DataGridTemplateColumn
            {
                Header = "متوسط الأداء السنوي",
                Width = 152,
                MinWidth = 138,
                SortMemberPath = "SORT_ANNUAL_AVG"
            };
            var avgBorder = new FrameworkElementFactory(typeof(Border));
            avgBorder.SetBinding(Border.BackgroundProperty, new Binding(nameof(AnnualEmployeeRowDto.GradeBgHex)));
            avgBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            avgBorder.SetValue(Border.PaddingProperty, new Thickness(9, 3, 9, 3));
            avgBorder.SetValue(Border.MarginProperty, new Thickness(4, 2, 4, 2));
            avgBorder.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            avgBorder.SetValue(Border.VerticalAlignmentProperty, VerticalAlignment.Center);

            var avgText = new FrameworkElementFactory(typeof(TextBlock));
            avgText.SetBinding(TextBlock.TextProperty, new Binding(nameof(AnnualEmployeeRowDto.AnnualAverageDisplay)));
            avgText.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(AnnualEmployeeRowDto.GradeFgHex)));
            avgText.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            avgText.SetValue(TextBlock.FontSizeProperty, 13.5);
            avgBorder.AppendChild(avgText);
            avgCol.CellTemplate = new DataTemplate { VisualTree = avgBorder };
            GridAnnualReport.Columns.Add(avgCol);

            // N+2: اتجاه المستوى (تحسن / استقرار / تراجع)
            var trendCol = new DataGridTemplateColumn
            {
                Header = "الاتجاه",
                Width = 96,
                MinWidth = 86,
                SortMemberPath = "SORT_TREND"
            };
            var trendBorder = new FrameworkElementFactory(typeof(Border));
            trendBorder.SetBinding(Border.BackgroundProperty, new Binding(nameof(AnnualEmployeeRowDto.TrendBgHex)));
            trendBorder.SetBinding(Border.ToolTipProperty, new Binding(nameof(AnnualEmployeeRowDto.TrendTooltip)));
            trendBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            trendBorder.SetValue(Border.PaddingProperty, new Thickness(7, 2, 7, 2));
            trendBorder.SetValue(Border.MarginProperty, new Thickness(3, 2, 3, 2));
            trendBorder.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            trendBorder.SetValue(Border.VerticalAlignmentProperty, VerticalAlignment.Center);

            var trendText = new FrameworkElementFactory(typeof(TextBlock));
            trendText.SetBinding(TextBlock.TextProperty, new Binding(nameof(AnnualEmployeeRowDto.TrendDisplay)));
            trendText.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(AnnualEmployeeRowDto.TrendFgHex)));
            trendText.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            trendText.SetValue(TextBlock.FontSizeProperty, 11.5);
            trendBorder.AppendChild(trendText);
            trendCol.CellTemplate = new DataTemplate { VisualTree = trendBorder };
            GridAnnualReport.Columns.Add(trendCol);

            // N+3: التقدير العام
            var gradeCol = new DataGridTemplateColumn
            {
                Header = "التقدير العام",
                Width = 110,
                MinWidth = 96,
                SortMemberPath = "SORT_GRADE"
            };
            var gradeBorder = new FrameworkElementFactory(typeof(Border));
            gradeBorder.SetBinding(Border.BackgroundProperty, new Binding(nameof(AnnualEmployeeRowDto.GradeBgHex)));
            gradeBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            gradeBorder.SetValue(Border.PaddingProperty, new Thickness(8, 2, 8, 2));
            gradeBorder.SetValue(Border.MarginProperty, new Thickness(3, 2, 3, 2));
            gradeBorder.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            gradeBorder.SetValue(Border.VerticalAlignmentProperty, VerticalAlignment.Center);

            var gradeText = new FrameworkElementFactory(typeof(TextBlock));
            gradeText.SetBinding(TextBlock.TextProperty, new Binding(nameof(AnnualEmployeeRowDto.GradeText)));
            gradeText.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(AnnualEmployeeRowDto.GradeFgHex)));
            gradeText.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            gradeText.SetValue(TextBlock.FontSizeProperty, 12.0);
            gradeBorder.AppendChild(gradeText);
            gradeCol.CellTemplate = new DataTemplate { VisualTree = gradeBorder };
            GridAnnualReport.Columns.Add(gradeCol);

            // N+4: إجمالي الحوافز بالسنة
            var incStyle = new Style(typeof(TextBlock));
            incStyle.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Center));
            incStyle.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
            incStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));
            incStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(180, 83, 9))));

            GridAnnualReport.Columns.Add(new DataGridTextColumn
            {
                Header = "إجمالي الحوافز\nبالفترة (ريال)",
                Binding = new Binding(nameof(AnnualEmployeeRowDto.TotalAnnualIncentiveDisplay)),
                ElementStyle = incStyle,
                Width = 115,
                MinWidth = 100,
                SortMemberPath = "SORT_INCENTIVE"
            });
        }

        private static List<AnnualEmployeeRowDto> SortAnnualRows(
            IEnumerable<AnnualEmployeeRowDto> src,
            string sortKey,
            ListSortDirection dir)
        {
            List<AnnualEmployeeRowDto> sorted;

            if (sortKey.StartsWith("DYN:", StringComparison.OrdinalIgnoreCase))
            {
                string dynColKey = sortKey[4..];
                // إبقاء الموظفين الذين ليس لهم تقييم لدى هذا المقيم (—) في أسفل الجدول دائماً سواء بالفرز التنازلي أو التصاعدي
                sorted = dir == ListSortDirection.Descending
                    ? src.OrderBy(r => r.GetNumericColumnAverage(dynColKey).HasValue ? 0 : 1)
                         .ThenByDescending(r => r.GetNumericColumnAverage(dynColKey) ?? 0m)
                         .ThenBy(r => r.EvaluationName)
                         .ToList()
                    : src.OrderBy(r => r.GetNumericColumnAverage(dynColKey).HasValue ? 0 : 1)
                         .ThenBy(r => r.GetNumericColumnAverage(dynColKey) ?? 0m)
                         .ThenBy(r => r.EvaluationName)
                         .ToList();
            }
            else
            {
                sorted = (sortKey, dir) switch
                {
                    ("SORT_ROW", ListSortDirection.Ascending) => src.OrderBy(r => r.AnnualAverageScore).ThenBy(r => r.EvaluationName).ToList(),
                    ("SORT_ROW", _) => src.OrderByDescending(r => r.AnnualAverageScore).ThenBy(r => r.EvaluationName).ToList(),

                    ("SORT_NAME", ListSortDirection.Ascending) => src.OrderBy(r => r.EvaluationName).ToList(),
                    ("SORT_NAME", _) => src.OrderByDescending(r => r.EvaluationName).ToList(),

                    ("SORT_BRANCH", ListSortDirection.Ascending) => src.OrderBy(r => r.BranchName).ThenByDescending(r => r.AnnualAverageScore).ToList(),
                    ("SORT_BRANCH", _) => src.OrderByDescending(r => r.BranchName).ThenByDescending(r => r.AnnualAverageScore).ToList(),

                    ("SORT_CATEGORY", ListSortDirection.Ascending) => src.OrderBy(r => r.CategoryName).ThenByDescending(r => r.AnnualAverageScore).ToList(),
                    ("SORT_CATEGORY", _) => src.OrderByDescending(r => r.CategoryName).ThenByDescending(r => r.AnnualAverageScore).ToList(),

                    ("SORT_JOB", ListSortDirection.Ascending) => src.OrderBy(r => r.FullJobDisplay).ThenByDescending(r => r.AnnualAverageScore).ToList(),
                    ("SORT_JOB", _) => src.OrderByDescending(r => r.FullJobDisplay).ThenByDescending(r => r.AnnualAverageScore).ToList(),

                    ("SORT_MONTHS", ListSortDirection.Ascending) => src.OrderBy(r => r.EvaluatedMonthsCount).ThenByDescending(r => r.AnnualAverageScore).ToList(),
                    ("SORT_MONTHS", _) => src.OrderByDescending(r => r.EvaluatedMonthsCount).ThenByDescending(r => r.AnnualAverageScore).ToList(),

                    ("SORT_TREND", ListSortDirection.Ascending) => src.OrderBy(r => r.TrendDelta.HasValue ? 0 : 1).ThenBy(r => r.TrendDelta ?? 0m).ToList(),
                    ("SORT_TREND", _) => src.OrderBy(r => r.TrendDelta.HasValue ? 0 : 1).ThenByDescending(r => r.TrendDelta ?? 0m).ToList(),

                    ("SORT_INCENTIVE", ListSortDirection.Ascending) => src.OrderBy(r => r.TotalAnnualIncentive).ThenBy(r => r.EvaluationName).ToList(),
                    ("SORT_INCENTIVE", _) => src.OrderByDescending(r => r.TotalAnnualIncentive).ThenBy(r => r.EvaluationName).ToList(),

                    (_, ListSortDirection.Ascending) => src.OrderBy(r => r.AnnualAverageScore).ThenBy(r => r.EvaluationName).ToList(),
                    _ => src.OrderByDescending(r => r.AnnualAverageScore).ThenBy(r => r.EvaluationName).ToList()
                };
            }

            for (int i = 0; i < sorted.Count; i++)
            {
                sorted[i].RowNumber = i + 1;
            }

            return sorted;
        }

        private void SyncAnnualSortColumnIndicator()
        {
            var matchedCol = GridAnnualReport.Columns
                .FirstOrDefault(c => string.Equals(c.SortMemberPath, _annualSortKey, StringComparison.OrdinalIgnoreCase));

            if (matchedCol == null)
            {
                _annualSortKey = "SORT_ANNUAL_AVG";
                _annualSortDirection = ListSortDirection.Descending;
                matchedCol = GridAnnualReport.Columns
                    .FirstOrDefault(c => string.Equals(c.SortMemberPath, _annualSortKey, StringComparison.OrdinalIgnoreCase));
            }

            foreach (var col in GridAnnualReport.Columns)
            {
                col.SortDirection = ReferenceEquals(col, matchedCol) ? _annualSortDirection : null;
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                foreach (var col in GridAnnualReport.Columns)
                {
                    col.SortDirection = string.Equals(col.SortMemberPath, _annualSortKey, StringComparison.OrdinalIgnoreCase)
                        ? _annualSortDirection
                        : null;
                }
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void GridAnnualReport_Sorting(object sender, DataGridSortingEventArgs e)
        {
            if (_currentAnnualReport == null || _currentAnnualReport.Rows.Count == 0)
                return;

            e.Handled = true;

            string sortKey = e.Column.SortMemberPath ?? "SORT_ANNUAL_AVG";
            ListSortDirection nextDir = string.Equals(sortKey, _annualSortKey, StringComparison.OrdinalIgnoreCase)
                ? (_annualSortDirection == ListSortDirection.Descending ? ListSortDirection.Ascending : ListSortDirection.Descending)
                : (sortKey == "SORT_NAME" || sortKey == "SORT_BRANCH" || sortKey == "SORT_CATEGORY" || sortKey == "SORT_JOB"
                    ? ListSortDirection.Ascending
                    : ListSortDirection.Descending);

            _annualSortKey = sortKey;
            _annualSortDirection = nextDir;

            var sorted = SortAnnualRows(_currentAnnualReport.Rows, _annualSortKey, _annualSortDirection);
            _currentAnnualReport.Rows = sorted;
            GridAnnualReport.ItemsSource = null;
            GridAnnualReport.ItemsSource = sorted;
            SyncAnnualSortColumnIndicator();
        }

        private void GridAnnualReport_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (_currentAnnualReport == null) return;
            if (GridAnnualReport.SelectedItem is AnnualEmployeeRowDto empRow)
            {
                var dlg = new AnnualEmployeeDetailsDialog(empRow, _currentAnnualReport.PeriodRangeTitle)
                {
                    Owner = Window.GetWindow(this)
                };
                dlg.ShowDialog();
            }
        }

        private async void BtnCalculateAnnualReport_Click(object sender, RoutedEventArgs e)
        {
            await RefreshAnnualReportFromDbAsync();
        }

        private async void AnnualPeriod_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isAnnualInitializing || !IsLoaded || !_hasLoadedAnnualOnce) return;
            await RefreshAnnualReportFromDbAsync();
        }

        private async void ChkAnnualClosedOnly_Changed(object sender, RoutedEventArgs e)
        {
            if (_isAnnualInitializing || !IsLoaded || !_hasLoadedAnnualOnce) return;
            await RefreshAnnualReportFromDbAsync();
        }

        private void BtnAnnualModeGroups_Click(object sender, RoutedEventArgs e)
        {
            if (_annualColumnMode == AnnualColumnMode.EvaluatorGroups) return;
            _annualColumnMode = AnnualColumnMode.EvaluatorGroups;
            UpdateAnnualModeButtonsVisual();
            ApplyAnnualLocalFiltersAndRebuildGrid();
        }

        private void BtnAnnualModeEvaluators_Click(object sender, RoutedEventArgs e)
        {
            if (_annualColumnMode == AnnualColumnMode.IndividualEvaluators) return;
            _annualColumnMode = AnnualColumnMode.IndividualEvaluators;
            UpdateAnnualModeButtonsVisual();
            ApplyAnnualLocalFiltersAndRebuildGrid();
        }

        private void AnnualLocalFilter_Changed(object sender, SelectionChangedEventArgs e)
        {
            ApplyAnnualLocalFiltersAndRebuildGrid();
        }

        private void ChkAnnualSelectAllCategories_Changed(object sender, RoutedEventArgs e)
        {
            if (_isAnnualInitializing || _isUpdatingAnnualCategories) return;

            bool checkAll = ChkAnnualSelectAllCategories.IsChecked == true;
            _isUpdatingAnnualCategories = true;
            foreach (var item in _annualCategoryItems)
            {
                item.IsSelected = checkAll;
            }
            UpdateAnnualCategoryDropdownText();
            _isUpdatingAnnualCategories = false;

            ApplyAnnualLocalFiltersAndRebuildGrid();
        }

        private void OnSingleAnnualCategoryToggled()
        {
            if (_isAnnualInitializing || _isUpdatingAnnualCategories) return;

            _isUpdatingAnnualCategories = true;
            bool allSelected = _annualCategoryItems.Count > 0 && _annualCategoryItems.All(x => x.IsSelected);
            ChkAnnualSelectAllCategories.IsChecked = allSelected;
            UpdateAnnualCategoryDropdownText();
            _isUpdatingAnnualCategories = false;

            ApplyAnnualLocalFiltersAndRebuildGrid();
        }

        private void UpdateAnnualCategoryDropdownText()
        {
            if (BtnAnnualCategoryDropDown == null) return;

            int total = _annualCategoryItems.Count;
            var selected = _annualCategoryItems.Where(x => x.IsSelected).ToList();

            if (total == 0 || selected.Count == total)
            {
                BtnAnnualCategoryDropDown.Tag = "جميع الفئات";
                BtnAnnualCategoryDropDown.ToolTip = "جميع الفئات محددة";
            }
            else if (selected.Count == 0)
            {
                BtnAnnualCategoryDropDown.Tag = "لم تُحدد فئة (0)";
                BtnAnnualCategoryDropDown.ToolTip = "لم يتم تحديد أي فئة — حدد فئة واحدة أو أكثر لعرض موظفيها";
            }
            else if (selected.Count <= 2)
            {
                string names = string.Join(" ، ", selected.Select(x => x.DisplayText));
                BtnAnnualCategoryDropDown.Tag = names;
                BtnAnnualCategoryDropDown.ToolTip = $"الفئات المحددة ({selected.Count}): {names}";
            }
            else
            {
                string names = string.Join(" ، ", selected.Select(x => x.DisplayText));
                BtnAnnualCategoryDropDown.Tag = $"({selected.Count}) فئات محددة";
                BtnAnnualCategoryDropDown.ToolTip = $"الفئات المحددة ({selected.Count}):\n{names}";
            }
        }

        private void AnnualLocalCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            ApplyAnnualLocalFiltersAndRebuildGrid();
        }

        private void TxtAnnualSearchEmployee_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (TxtAnnualSearchPlaceholder != null)
            {
                TxtAnnualSearchPlaceholder.Visibility = string.IsNullOrEmpty(TxtAnnualSearchEmployee.Text)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
            ApplyAnnualLocalFiltersAndRebuildGrid();
        }

        private async void BtnExportAnnualExcel_Click(object sender, RoutedEventArgs e)
        {
            if (_currentAnnualReport == null)
            {
                await RefreshAnnualReportFromDbAsync();
            }

            if (_currentAnnualReport == null || _currentAnnualReport.Rows.Count == 0)
            {
                MessageBox.Show("لا توجد بيانات في التقرير السنوي لتصديرها.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var sfd = new SaveFileDialog
            {
                Title = "تصدير التقرير السنوي للأداء وتفاصيل الشهور إلى Excel (3 أوراق)",
                Filter = "Excel Workbook (*.xlsx)|*.xlsx",
                FileName = $"التقرير_السنوي_لمتوسط_الأداء_{_currentAnnualReport.FromYear}_{_currentAnnualReport.ToYear}.xlsx"
            };

            if (sfd.ShowDialog() != true)
                return;

            await MainWindow.ShowGlobalBusyAsync(
                "جاري تصدير التقرير السنوي إلى Excel (3 أوراق)...",
                "يتم إنشاء أوراق: (1) مجموعات المقيمين، (2) أسماء المقيمين، (3) تفاصيل تطور الشهور...");
            try
            {
                var snap = _currentAnnualReport;
                string outPath = sfd.FileName;
                await Task.Run(() => _annualService.ExportAnnualReportToExcel(snap, outPath));
                MainWindow.HideGlobalBusy();

                var openNow = MessageBox.Show(
                    $"✔ تم تصدير ملف التقرير السنوي بـ (3 أوراق) بنجاح:\n" +
                    "1. الأداء السنوي ومجموعات المقيمين\n" +
                    "2. الأداء السنوي وأسماء المقيمين\n" +
                    "3. تفاصيل تطور الشهور\n\n" +
                    $"المسار:\n{outPath}\n\nهل تريد فتح ملف الإكسل الآن؟",
                    "تم تصدير التقرير السنوي (Excel)",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information);

                if (openNow == MessageBoxResult.Yes)
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = outPath,
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception ex)
            {
                MainWindow.HideGlobalBusy();
                MessageBox.Show($"حدث خطأ أثناء تصدير ملف الإكسل:\n{ex.Message}", "خطأ تصدير", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void BtnExportAnnualPdf_Click(object sender, RoutedEventArgs e)
        {
            if (_currentAnnualReport == null)
            {
                await RefreshAnnualReportFromDbAsync();
            }

            if (_currentAnnualReport == null || _currentAnnualReport.Rows.Count == 0)
            {
                MessageBox.Show("لا توجد بيانات في التقرير السنوي لطباعتها.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var sfd = new SaveFileDialog
            {
                Title = "طباعة وتصدير التقرير السنوي لمتوسط الأداء بحجم A4 (PDF)",
                Filter = "PDF Document (*.pdf)|*.pdf",
                FileName = $"التقرير_السنوي_لمتوسط_الأداء_{_currentAnnualReport.FromYear}_{_currentAnnualReport.ToYear}.pdf"
            };

            if (sfd.ShowDialog() != true)
                return;

            await MainWindow.ShowGlobalBusyAsync(
                "جاري تجهيز التقرير السنوي بصيغة PDF...",
                "يرجى الانتظار بينما يتم تنسيق صفحات التقرير السنوي بحجم A4...");
            try
            {
                var snap = _currentAnnualReport;
                string outPath = sfd.FileName;
                await Task.Run(() => _annualService.ExportAnnualReportToPdf(snap, outPath));
                MainWindow.HideGlobalBusy();

                var openNow = MessageBox.Show(
                    $"✔ تم توليد كشف التقرير السنوي الرسمي بحجم A4 بنجاح في المسار:\n{outPath}\n\nهل تريد فتح الملف الآن لمعاينته وطباعته؟",
                    "تم توليد التقرير السنوي (PDF)",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information);

                if (openNow == MessageBoxResult.Yes)
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = outPath,
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception ex)
            {
                MainWindow.HideGlobalBusy();
                MessageBox.Show($"حدث خطأ أثناء توليد ملف الـ PDF:\n{ex.Message}", "خطأ طباعة", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
