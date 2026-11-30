using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;
using SchoolEvaluationERP.Models;
using SchoolEvaluationERP.Services;

namespace SchoolEvaluationERP.Views
{
    public partial class ScoreEntryView : UserControl, IUnsavedChangesGuard
    {
        private const int FirstCriteriaColIndex = 5;

        private readonly WeeklyEvaluationService _service = new();
        private WeeklyEvaluationWorkspaceModel? _currentWorkspace;
        private WeeklyEntrySheetModel? _activeSheet;
        private bool _isSuppressingSelectionEvents;
        private bool _isSuppressingSearchEvents;
        private bool _isReadOnlyMode;
        private bool _isHorizontalAdvance = true;
        private bool _hasUnsavedChanges;
        private TemplateSummaryDto? _lastLoadedTemplate;
        private int? _lastLoadedYear;
        private int? _lastLoadedMonth;
        private DashboardNavigationRequest? _pendingNavRequest;

        public bool HasUnsavedChanges => _hasUnsavedChanges && !_isReadOnlyMode;

        public async Task<bool> ConfirmSaveOrDiscardBeforeLeaveAsync(string actionLabel = "مغادرة الصفحة")
        {
            try
            {
                GridWeeklyScores.CommitEdit(DataGridEditingUnit.Cell, true);
                GridWeeklyScores.CommitEdit(DataGridEditingUnit.Row, true);
            }
            catch { }

            if (!HasUnsavedChanges) return true;

            var choice = UnsavedChangesPromptHelper.ShowSaveDiscardCancelPrompt(
                "درجات تقييم غير محفوظة",
                "توجد درجات تقييم قمت بإدخالها أو تعديلها ولم يتم حفظها بعد.",
                actionLabel);

            if (choice == MessageBoxResult.Yes)
            {
                return await SaveMonthlyEvaluationCoreAsync(promptForPartialIfIncomplete: false, reloadAfterSave: false, showSuccessDialog: false);
            }

            if (choice == MessageBoxResult.No)
            {
                _hasUnsavedChanges = false;
                UpdateSaveButtonDirtyLabel();
                return true;
            }

            return false;
        }

        private void MarkScoresDirty()
        {
            if (_isReadOnlyMode || _currentWorkspace == null) return;
            if (!_hasUnsavedChanges)
            {
                _hasUnsavedChanges = true;
                UpdateSaveButtonDirtyLabel();
            }
        }

        private void UpdateSaveButtonDirtyLabel()
        {
            if (BtnSaveMonthlyEvaluation == null || _currentWorkspace == null) return;
            bool isExisting = _currentWorkspace.RecordID > 0;
            string baseText = isExisting
                ? "💾 حفظ التعديلات على تقييم الشهر"
                : "💾 حفظ واعتماد تقييم الشهر";
            BtnSaveMonthlyEvaluation.Content = HasUnsavedChanges ? $"{baseText} *" : baseText;
        }

        private void AttachDirtyTrackingToWorkspace(WeeklyEvaluationWorkspaceModel workspace)
        {
            foreach (var sheet in workspace.Sheets)
            {
                foreach (var emp in sheet.EmployeeRows)
                {
                    emp.PropertyChanged -= ScoreRow_PropertyChanged;
                    emp.PropertyChanged += ScoreRow_PropertyChanged;
                }
            }
        }

        private void ScoreRow_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "Item[]")
            {
                MarkScoresDirty();
            }
        }

        private bool IsAdmin => AuthService.CurrentSession?.IsAdmin == true;
        private bool CanInsert => AuthService.CurrentSession?.HasPermission("ScoreEntry", "insert") == true;
        private bool CanUpdate => AuthService.CurrentSession?.HasPermission("ScoreEntry", "update") == true;

        public ScoreEntryView(DashboardNavigationRequest? navRequest = null)
        {
            _pendingNavRequest = navRequest;
            _isSuppressingSelectionEvents = true;
            InitializeComponent();
            PreviewKeyDown += UserControl_PreviewKeyDown;
            GridWeeklyScores.PreviewKeyDown += GridWeeklyScores_PreviewKeyDown;
            _isSuppressingSelectionEvents = false;
            UpdateDirectionButtonsVisual();

            Loaded += async (_, _) =>
            {
                await InitializeSelectorsAsync();
            };
        }

        private void BtnNavHorizontal_Click(object sender, RoutedEventArgs e)
        {
            _isHorizontalAdvance = true;
            UpdateDirectionButtonsVisual();
        }

        private void BtnNavVertical_Click(object sender, RoutedEventArgs e)
        {
            _isHorizontalAdvance = false;
            UpdateDirectionButtonsVisual();
        }

        private void UpdateDirectionButtonsVisual()
        {
            var primaryStyle = TryFindResource("PrimaryButton") as Style;
            var secondaryStyle = TryFindResource("SecondaryButton") as Style;

            if (primaryStyle != null && secondaryStyle != null)
            {
                BtnNavHorizontal.Style = _isHorizontalAdvance ? primaryStyle : secondaryStyle;
                BtnNavVertical.Style = !_isHorizontalAdvance ? primaryStyle : secondaryStyle;
            }
        }

        private async Task InitializeSelectorsAsync()
        {
            BtnImportBulkMultiMonthExcel.Visibility = IsAdmin ? Visibility.Visible : Visibility.Collapsed;
            _isSuppressingSelectionEvents = true;

            int currentYear = DateTime.Now.Year;
            int targetYear = _pendingNavRequest?.Year > 0 ? _pendingNavRequest.Year : currentYear;
            int targetMonth = _pendingNavRequest?.Month is >= 1 and <= 12 ? _pendingNavRequest.Month : DateTime.Now.Month;

            var years = new List<int> { currentYear - 1, currentYear, currentYear + 1, currentYear + 2 };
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

            var templates = await _service.GetActiveTemplatesForEntryAsync(evalYear: targetYear, evalMonth: targetMonth);
            CmbTemplate.ItemsSource = templates;

            if (templates.Count > 0)
            {
                TemplateSummaryDto? targetTmpl = null;
                if (_pendingNavRequest?.EvaluatorId is int navEvalId && navEvalId > 0)
                {
                    targetTmpl = templates.FirstOrDefault(t => t.EvaluatorID == navEvalId);
                }
                if (targetTmpl == null && _pendingNavRequest?.TemplateId is int navTmplId && navTmplId > 0)
                {
                    targetTmpl = templates.FirstOrDefault(t => t.TemplateID == navTmplId);
                }

                CmbTemplate.SelectedItem = targetTmpl ?? templates[0];
                _isSuppressingSelectionEvents = false;

                bool jumpToMissing = _pendingNavRequest?.JumpToFirstMissingEmployee == true;
                _pendingNavRequest = null;

                await LoadSelectedMonthWorkspaceAsync();

                if (jumpToMissing && _currentWorkspace != null &&
                    _currentWorkspace.Sheets.Any(s => s.EmployeeRows.Any(r => r.HasAnyEmptyCriteria)))
                {
                    BtnMissingScoresAlert_Click(this, new RoutedEventArgs());
                }
            }
            else
            {
                _isSuppressingSelectionEvents = false;
                _pendingNavRequest = null;
                SetEmptyState("لا توجد قوالب تقييم منشأة بعد. يرجى إنشاء قالب تقييم في شاشة (3. قوالب التقييم) أولاً.");
            }
        }

        private void SetEmptyState(string message)
        {
            _hasUnsavedChanges = false;
            _currentWorkspace = null;
            _activeSheet = null;
            ClearEmployeeSearch(suppressRefresh: true);
            TxtWorkspaceHeader.Text = message;
            BadgeMonthStatus.Visibility = Visibility.Collapsed;
            BtnMissingScoresAlert.Visibility = Visibility.Collapsed;

            BtnUnlockSavedMonthEdit.Visibility = Visibility.Collapsed;
            BtnSyncTemplateEmployees.Visibility = Visibility.Collapsed;
            if (BtnDeleteMonthlyEvaluation != null) BtnDeleteMonthlyEvaluation.Visibility = Visibility.Collapsed;
            BtnImportScoresExcel.IsEnabled = false;
            BtnFillFullMarksAll.IsEnabled = false;
            BtnFillFullMarksSelected.IsEnabled = false;
            BtnClearMarksZero.IsEnabled = false;
            BtnSaveMonthlyEvaluation.IsEnabled = false;
            GridWeeklyScores.Columns.Clear();
            GridWeeklyScores.ItemsSource = null;
            StackSheetTabs.Children.Clear();
            TxtSheetAverageBadge.Text = "متوسط درجات الورقة: 0 / 100";
        }

        private async void CmbTemplate_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isSuppressingSelectionEvents) return;

            var nextTemplate = CmbTemplate.SelectedItem as TemplateSummaryDto;
            if (_lastLoadedTemplate != null && nextTemplate != null && nextTemplate.TemplateID != _lastLoadedTemplate.TemplateID && HasUnsavedChanges)
            {
                _isSuppressingSelectionEvents = true;
                CmbTemplate.SelectedItem = _lastLoadedTemplate;
                _isSuppressingSelectionEvents = false;

                if (!await ConfirmSaveOrDiscardBeforeLeaveAsync("تغيير المقيم / القالب"))
                    return;

                _isSuppressingSelectionEvents = true;
                CmbTemplate.SelectedItem = nextTemplate;
                _isSuppressingSelectionEvents = false;
            }

            ClearEmployeeSearch(suppressRefresh: true);
            await LoadSelectedMonthWorkspaceAsync();
        }

        private async void PeriodFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isSuppressingSelectionEvents) return;

            if (_lastLoadedYear.HasValue && _lastLoadedMonth.HasValue &&
                CmbYear.SelectedItem is int nextY && CmbMonth.SelectedValue is int nextM &&
                (nextY != _lastLoadedYear.Value || nextM != _lastLoadedMonth.Value) &&
                HasUnsavedChanges)
            {
                _isSuppressingSelectionEvents = true;
                CmbYear.SelectedItem = _lastLoadedYear.Value;
                CmbMonth.SelectedValue = _lastLoadedMonth.Value;
                _isSuppressingSelectionEvents = false;

                if (!await ConfirmSaveOrDiscardBeforeLeaveAsync("تغيير السنة أو الشهر"))
                    return;

                _isSuppressingSelectionEvents = true;
                CmbYear.SelectedItem = nextY;
                CmbMonth.SelectedValue = nextM;
                _isSuppressingSelectionEvents = false;
            }

            ClearEmployeeSearch(suppressRefresh: true);
            await LoadSelectedMonthWorkspaceAsync();
        }

        private async void BtnReloadWorkspace_Click(object sender, RoutedEventArgs e)
        {
            if (!await ConfirmSaveOrDiscardBeforeLeaveAsync("تحديث الاستمارة")) return;
            await LoadSelectedMonthWorkspaceAsync();
        }

        private async Task LoadSelectedMonthWorkspaceAsync()
        {
            if (CmbTemplate.SelectedItem is not TemplateSummaryDto selectedTemplate ||
                CmbYear.SelectedItem is not int year ||
                CmbMonth.SelectedValue is not int month)
            {
                return;
            }

            var monthStatus = await _service.GetMonthStatusAsync(selectedTemplate.TemplateID, year, month);

            if (monthStatus.IsAlreadyEntered && monthStatus.ExistingRecordId.HasValue)
            {
                _currentWorkspace = await _service.LoadSavedRecordWorkspaceAsync(monthStatus.ExistingRecordId.Value, enforceAssignedUserScope: true);
                _isReadOnlyMode = true;
            }
            else
            {
                _currentWorkspace = await _service.PrepareNewWorkspaceAsync(selectedTemplate.TemplateID, year, month);
                _isReadOnlyMode = !CanInsert || (_currentWorkspace?.IsMonthLocked == true) || (_currentWorkspace?.CanBeModified == false);
            }

            if (_currentWorkspace == null || _currentWorkspace.Sheets.Count == 0)
            {
                SetEmptyState("تعذر تحميل أوراق هذا القالب. تأكد من احتواء القالب على ورقة عمل واحدة وموظفين مستمرين.");
                return;
            }

            _hasUnsavedChanges = false;
            _lastLoadedTemplate = selectedTemplate;
            _lastLoadedYear = year;
            _lastLoadedMonth = month;
            AttachDirtyTrackingToWorkspace(_currentWorkspace);

            ActivateSheet(_currentWorkspace.Sheets[0]);
        }

        private void ActivateSheet(WeeklyEntrySheetModel sheet)
        {
            if (_currentWorkspace == null) return;
            _activeSheet = sheet;

            if (_currentWorkspace.IsMonthLocked)
            {
                _isReadOnlyMode = true;
            }

            bool isExistingSavedRecord = _currentWorkspace.RecordID > 0;
            bool canBeModifiedInSystem = _currentWorkspace.CanBeModified && !_currentWorkspace.IsMonthLocked;
            bool hasPermissionToEdit = isExistingSavedRecord
                ? (CanUpdate && canBeModifiedInSystem)
                : (CanInsert && canBeModifiedInSystem);
            bool canEditNow = !_isReadOnlyMode && hasPermissionToEdit;

            string monthName = IncentiveCalculatorService.GetArabicMonthName(_currentWorkspace.EvalMonth);
            string groupInfo = string.IsNullOrWhiteSpace(_currentWorkspace.GroupName) ? "" : $" [{_currentWorkspace.GroupName}]";
            TxtWorkspaceHeader.Text = $"المقيم: {_currentWorkspace.EvaluatorName}{groupInfo}  —  التقييم الشهري لشهر {monthName} {_currentWorkspace.EvalYear} م";

            BadgeMonthStatus.Visibility = Visibility.Visible;
            if (isExistingSavedRecord)
            {
                if (canEditNow)
                {
                    BadgeMonthStatus.Background = new SolidColorBrush(Color.FromRgb(239, 246, 255));
                    BadgeMonthStatus.BorderBrush = new SolidColorBrush(Color.FromRgb(147, 197, 253));
                    TxtBadgeMonthStatus.Foreground = new SolidColorBrush(Color.FromRgb(30, 64, 175));
                    TxtBadgeMonthStatus.Text = "✏ وضع تعديل تقييم الشهر المحفوظ";
                    BtnUnlockSavedMonthEdit.Visibility = Visibility.Collapsed;
                }
                else
                {
                    BadgeMonthStatus.Background = new SolidColorBrush(Color.FromRgb(254, 243, 199));
                    BadgeMonthStatus.BorderBrush = new SolidColorBrush(Color.FromRgb(252, 211, 77));
                    TxtBadgeMonthStatus.Foreground = new SolidColorBrush(Color.FromRgb(146, 64, 14));
                    int savedMissingCount = _currentWorkspace.Sheets.Sum(s => s.EmployeeRows.Count(r => r.HasAnyEmptyCriteria));
                    TxtBadgeMonthStatus.Text = !canBeModifiedInSystem
                        ? "🔒 تم حذف القالب أو الموظفين — هذا السجل مقفل تاريخياً للقراءة فقط"
                        : (savedMissingCount > 0
                            ? $"⏳ تقييم جزئي محفوظ — متبقي ({savedMissingCount}) موظف لإكماله"
                            : "🔒 تم إدخال تقييم هذا الشهر مسبقاً (وضع القراءة فقط)");
                    BtnUnlockSavedMonthEdit.Visibility = (CanUpdate && canBeModifiedInSystem) ? Visibility.Visible : Visibility.Collapsed;
                }
            }
            else
            {
                BadgeMonthStatus.Background = new SolidColorBrush(Color.FromRgb(236, 253, 245));
                BadgeMonthStatus.BorderBrush = new SolidColorBrush(Color.FromRgb(167, 243, 208));
                TxtBadgeMonthStatus.Foreground = new SolidColorBrush(Color.FromRgb(4, 120, 87));
                TxtBadgeMonthStatus.Text = canEditNow ? "✔ شهر جديد متاح للإدخال" : "🔒 وضع القراءة فقط (لا تملك صلاحية الإضافة)";
                BtnUnlockSavedMonthEdit.Visibility = Visibility.Collapsed;
            }

            BtnSyncTemplateEmployees.Visibility = (isExistingSavedRecord && canEditNow) ? Visibility.Visible : Visibility.Collapsed;
            BtnDeleteMonthlyEvaluation.Visibility = (IsAdmin && isExistingSavedRecord && !_currentWorkspace.IsMonthLocked)
                ? Visibility.Visible
                : Visibility.Collapsed;
            BtnDeleteMonthlyEvaluation.IsEnabled = IsAdmin && isExistingSavedRecord && !_currentWorkspace.IsMonthLocked;
            BtnImportScoresExcel.IsEnabled = canEditNow;
            BtnFillFullMarksAll.IsEnabled = canEditNow;
            BtnFillFullMarksSelected.IsEnabled = canEditNow;
            BtnClearMarksZero.IsEnabled = canEditNow;
            BtnSaveMonthlyEvaluation.IsEnabled = canEditNow;
            if (_currentWorkspace.IsMonthLocked)
            {
                BadgeMonthStatus.Background = new SolidColorBrush(Color.FromRgb(254, 242, 242));
                BadgeMonthStatus.BorderBrush = new SolidColorBrush(Color.FromRgb(254, 202, 202));
                TxtBadgeMonthStatus.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));
                TxtBadgeMonthStatus.Text = $"🔒 شهر معتمد ومغلق نهائياً ({_currentWorkspace.LockedByUserName}) — للقراءة فقط";
                BtnUnlockSavedMonthEdit.Visibility = Visibility.Collapsed;
                BtnSyncTemplateEmployees.Visibility = Visibility.Collapsed;
                BtnDeleteMonthlyEvaluation.Visibility = Visibility.Collapsed;
            }

            if (!string.IsNullOrWhiteSpace(_currentWorkspace.UnmatchedEmployeesWarning))
            {
                TxtWorkspaceHint.Text = _currentWorkspace.UnmatchedEmployeesWarning;
                TxtWorkspaceHint.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));
            }
            else
            {
                TxtWorkspaceHint.Text = "💡 تلميح الإدخال السريع: بمجرد كتابة الدرجة ينتقل المؤشر تلقائياً للخلية التالية حسب الاتجاه المحدد.";
                TxtWorkspaceHint.Foreground = TryFindResource("TextSecondaryBrush") as Brush ?? Brushes.SlateGray;
            }

            BtnSaveMonthlyEvaluation.Content = isExistingSavedRecord
                ? "💾 حفظ التعديلات على تقييم الشهر"
                : "💾 حفظ واعتماد تقييم الشهر";

            RebuildScoresDataGrid(canEditNow);
            RebuildBottomSheetTabsBar();
            UpdateSheetAverageBadge();
        }

        private void BtnUnlockSavedMonthEdit_Click(object sender, RoutedEventArgs e)
        {
            if (_currentWorkspace == null || _currentWorkspace.IsMonthLocked)
            {
                MessageBox.Show("هذا الشهر معتمد ومغلق نهائياً ولا يمكن تعديل درجاته إلا بعد فك الإغلاق من مدير النظام.", "شهر مغلق", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!CanUpdate)
            {
                MessageBox.Show("عذراً، لا تملك صلاحية (تعديل) لتحديث درجات التقييمات المحفوظة.", "تنبيه صلاحيات", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _isReadOnlyMode = false;
            if (_activeSheet != null)
            {
                ActivateSheet(_activeSheet);
            }
        }

        private async void BtnSyncTemplateEmployees_Click(object sender, RoutedEventArgs e)
        {
            if (_currentWorkspace == null || _currentWorkspace.RecordID <= 0 || _isReadOnlyMode)
                return;

            GridWeeklyScores.CommitEdit(DataGridEditingUnit.Cell, true);
            GridWeeklyScores.CommitEdit(DataGridEditingUnit.Row, true);

            int latestTemplateId = (CmbTemplate.SelectedItem as TemplateSummaryDto)?.TemplateID ?? _currentWorkspace.TemplateID;

            BtnSyncTemplateEmployees.IsEnabled = false;
            string originalContent = BtnSyncTemplateEmployees.Content?.ToString() ?? "🔄 مزامنة الموظفين مع القالب";
            BtnSyncTemplateEmployees.Content = "⏳ جاري المقارنة مع القالب...";

            TemplateSyncComparisonResult comparison;
            try
            {
                comparison = await _service.CompareWorkspaceWithLatestTemplateAsync(_currentWorkspace, latestTemplateId);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"تعذر مقارنة الشهر الحالي مع القالب:\n{ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            finally
            {
                BtnSyncTemplateEmployees.Content = originalContent;
                BtnSyncTemplateEmployees.IsEnabled = true;
            }

            if (!comparison.HasAnyDifferences)
            {
                MessageBox.Show(
                    "قائمة الموظفين في جميع أوراق هذا الشهر مطابقة تماماً لأحدث نسخة من القالب — لا توجد فروقات للإضافة أو الإزالة.",
                    "القالب متطابق بالكامل",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            int currentTotalEmps = _currentWorkspace.Sheets.Sum(s => s.EmployeeRows.Count);
            var dlg = new SyncTemplateEmployeesDialog(_currentWorkspace, comparison, currentTotalEmps)
            {
                Owner = Window.GetWindow(this)
            };

            if (dlg.ShowDialog() != true)
                return;

            int addedCount = 0;
            int removedCount = 0;
            WeeklyEntrySheetModel? firstAddedSheet = null;
            var newlyAddedRowsOnFirstSheet = new List<WeeklyScoreRowViewModel>();
            var createdNewSheetsBySourceId = new Dictionary<int, WeeklyEntrySheetModel>();

            // 1. إضافة الموظفين الجدد المختارين إلى أوراقهم المقابلة
            foreach (var item in dlg.SelectedToAdd)
            {
                if (item.SourceLatestEmployeeRow == null || item.SourceLatestSheet == null)
                    continue;

                WeeklyEntrySheetModel targetSheet;
                if (item.MatchedSavedSheet != null)
                {
                    targetSheet = item.MatchedSavedSheet;
                }
                else
                {
                    int srcSheetId = item.SourceLatestSheet.SheetID;
                    if (!createdNewSheetsBySourceId.TryGetValue(srcSheetId, out targetSheet!))
                    {
                        targetSheet = new WeeklyEntrySheetModel
                        {
                            SheetID = item.SourceLatestSheet.SheetID,
                            SheetName = item.SourceLatestSheet.SheetName,
                            TargetCategoryName = item.SourceLatestSheet.TargetCategoryName,
                            SortOrder = _currentWorkspace.Sheets.Count + 1,
                            CriteriaColumns = item.SourceLatestSheet.CriteriaColumns.ToList(),
                            EmployeeRows = new System.Collections.ObjectModel.ObservableCollection<WeeklyScoreRowViewModel>()
                        };
                        _currentWorkspace.Sheets.Add(targetSheet);
                        createdNewSheetsBySourceId[srcSheetId] = targetSheet;
                    }
                }

                if (targetSheet.EmployeeRows.Any(x => x.EmployeeID == item.EmployeeID))
                    continue;

                var src = item.SourceLatestEmployeeRow;
                var newRow = new WeeklyScoreRowViewModel
                {
                    EmployeeID = src.EmployeeID,
                    RowOrder = targetSheet.EmployeeRows.Count + 1,
                    EvaluationName = src.EvaluationName,
                    SystemName = src.SystemName,
                    BranchName = src.BranchName,
                    CategoryName = src.CategoryName,
                    JobTitle = src.JobTitle,
                    JobTypeName = src.JobTypeName,
                    HasIncentive = src.HasIncentive,
                    IsContinuing = src.IsContinuing,
                    EvaluatorWeight = src.EvaluatorWeight
                };

                newRow.InitializeCriteria(
                    targetSheet.CriteriaColumns,
                    savedScoresByCriteriaId: null,
                    savedBalancingDelta: 0m,
                    isCountBased: _currentWorkspace.IsCountBasedEvaluation,
                    maxAllowedCount: _currentWorkspace.MaxAllowedCount,
                    savedRawCountsByCriteriaId: null);

                targetSheet.EmployeeRows.Add(newRow);
                addedCount++;

                if (firstAddedSheet == null)
                {
                    firstAddedSheet = targetSheet;
                }
                if (ReferenceEquals(targetSheet, firstAddedSheet))
                {
                    newlyAddedRowsOnFirstSheet.Add(newRow);
                }
            }

            // 2. إزالة الموظفين المختارين من أوراقهم
            foreach (var item in dlg.SelectedToRemove)
            {
                if (item.ExistingSavedSheet == null || item.ExistingSavedEmployeeRow == null)
                    continue;

                if (item.ExistingSavedSheet.EmployeeRows.Remove(item.ExistingSavedEmployeeRow))
                {
                    removedCount++;
                }
            }

            // 3. تنظيف أي ورقة أصبحت فارغة بالكامل (مع الإبقاء على ورقة واحدة على الأقل) وإعادة الترقيم
            if (_currentWorkspace.Sheets.Count > 1)
            {
                var emptySheets = _currentWorkspace.Sheets.Where(s => s.EmployeeRows.Count == 0).ToList();
                foreach (var emptySheet in emptySheets)
                {
                    if (_currentWorkspace.Sheets.Count > 1)
                    {
                        _currentWorkspace.Sheets.Remove(emptySheet);
                    }
                }
            }

            foreach (var sheet in _currentWorkspace.Sheets)
            {
                for (int i = 0; i < sheet.EmployeeRows.Count; i++)
                {
                    sheet.EmployeeRows[i].RowOrder = i + 1;
                }
            }

            // 4. تنشيط الورقة المناسبة وتحديد الموظفين الجدد مباشرة لتسهيل إدخال درجاتهم
            WeeklyEntrySheetModel sheetToActivate = firstAddedSheet != null && _currentWorkspace.Sheets.Contains(firstAddedSheet)
                ? firstAddedSheet
                : (_activeSheet != null && _currentWorkspace.Sheets.Contains(_activeSheet)
                    ? _activeSheet
                    : _currentWorkspace.Sheets[0]);

            ActivateSheet(sheetToActivate);

            if (newlyAddedRowsOnFirstSheet.Count > 0 && ReferenceEquals(sheetToActivate, firstAddedSheet))
            {
                GridWeeklyScores.SelectedItems.Clear();
                foreach (var addedRow in newlyAddedRowsOnFirstSheet)
                {
                    GridWeeklyScores.SelectedItems.Add(addedRow);
                }
                GridWeeklyScores.ScrollIntoView(newlyAddedRowsOnFirstSheet[0]);
            }

            if (addedCount > 0 || removedCount > 0)
            {
                AttachDirtyTrackingToWorkspace(_currentWorkspace);
                MarkScoresDirty();
            }

            TxtWorkspaceHint.Text =
                $"⚠ تم تطبيق المزامنة على الجدول (إضافة {addedCount} موظف | إزالة {removedCount} موظف) — راجع/أدخل الدرجات ثم اضغط (💾 حفظ التعديلات على تقييم الشهر) لاعتماد التغيير نهائياً.";
            TxtWorkspaceHint.Foreground = new SolidColorBrush(Color.FromRgb(180, 83, 9));
        }

        private void RebuildScoresDataGrid(bool canEditNow)
        {
            GridWeeklyScores.Columns.Clear();
            if (_activeSheet == null) return;

            var wrapStyle = TryFindResource("WrappingCellTextStyle") as Style;

            // العمود 0: م
            GridWeeklyScores.Columns.Add(new DataGridTextColumn
            {
                Header = "م",
                Binding = new Binding("RowOrder"),
                ElementStyle = wrapStyle,
                IsReadOnly = true,
                Width = 48,
                MinWidth = 48
            });

            // العمود 1: الاسم التقييمي
            GridWeeklyScores.Columns.Add(new DataGridTextColumn
            {
                Header = "الاسم التقييمي للموظف",
                Binding = new Binding("EvaluationName"),
                ElementStyle = wrapStyle,
                IsReadOnly = true,
                Width = 195,
                MinWidth = 175
            });

            // العمود 2: الفرع
            GridWeeklyScores.Columns.Add(new DataGridTextColumn
            {
                Header = "الفرع",
                Binding = new Binding("BranchName"),
                ElementStyle = wrapStyle,
                IsReadOnly = true,
                Width = 85,
                MinWidth = 75
            });

            // العمود 3: الوظيفة ونوعها
            GridWeeklyScores.Columns.Add(new DataGridTextColumn
            {
                Header = "الوظيفة ونوعها",
                Binding = new Binding("FullJobDisplay"),
                ElementStyle = wrapStyle,
                IsReadOnly = true,
                Width = 135,
                MinWidth = 120
            });

            // العمود 4: الحافز
            GridWeeklyScores.Columns.Add(new DataGridTextColumn
            {
                Header = "الحافز",
                Binding = new Binding("IncentiveBadgeDisplay"),
                ElementStyle = wrapStyle,
                IsReadOnly = true,
                Width = 95,
                MinWidth = 85
            });

            var scoreDisplayStyle = new Style(typeof(TextBlock));
            scoreDisplayStyle.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Center));
            scoreDisplayStyle.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
            scoreDisplayStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));
            scoreDisplayStyle.Setters.Add(new Setter(TextBlock.FontSizeProperty, 14.5));
            scoreDisplayStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(30, 64, 175))));

            var scoreEditStyle = new Style(typeof(TextBox));
            scoreEditStyle.Setters.Add(new Setter(TextBox.TextAlignmentProperty, TextAlignment.Center));
            scoreEditStyle.Setters.Add(new Setter(TextBox.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            scoreEditStyle.Setters.Add(new Setter(TextBox.FontWeightProperty, FontWeights.Bold));
            scoreEditStyle.Setters.Add(new Setter(TextBox.FontSizeProperty, 14.5));
            scoreEditStyle.Setters.Add(new Setter(TextBox.BackgroundProperty, new SolidColorBrush(Color.FromRgb(239, 246, 255))));

            // الأعمدة الديناميكية للمبادئ ابتداءً من الفهرس FirstCriteriaColIndex = 5
            for (int i = 0; i < _activeSheet.CriteriaColumns.Count; i++)
            {
                var crit = _activeSheet.CriteriaColumns[i];

                string subHeaderText = (_currentWorkspace != null && _currentWorkspace.IsCountBasedEvaluation)
                    ? $"(الحد المسموح: {_currentWorkspace.MaxAllowedCount} — ما زاد = 0)"
                    : $"(من {crit.MaxScore:0} درجة)";

                var headerPanel = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = $"{crit.CriteriaTitle}\n{subHeaderText}"
                };
                headerPanel.Children.Add(new TextBlock
                {
                    Text = crit.CriteriaTitle,
                    FontSize = 12,
                    LineHeight = 17,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    MaxHeight = 54,
                    TextWrapping = TextWrapping.Wrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    TextAlignment = TextAlignment.Center,
                    MaxWidth = _activeSheet.CriteriaColumns.Count <= 3 ? 320 : 200,
                    FontWeight = FontWeights.Bold
                });
                headerPanel.Children.Add(new TextBlock
                {
                    Text = subHeaderText,
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    MaxWidth = 160,
                    Margin = new Thickness(0, 1, 0, 0),
                    Foreground = new SolidColorBrush(Color.FromRgb(51, 65, 85))
                });

                var col = new DataGridTextColumn
                {
                    Header = headerPanel,
                    Binding = new Binding($"[{i}]")
                    {
                        Mode = BindingMode.TwoWay,
                        UpdateSourceTrigger = UpdateSourceTrigger.LostFocus
                    },
                    ElementStyle = scoreDisplayStyle,
                    EditingElementStyle = scoreEditStyle,
                    IsReadOnly = !canEditNow,
                    Width = _activeSheet.CriteriaColumns.Count <= 3
                        ? new DataGridLength(1, DataGridLengthUnitType.Star)
                        : new DataGridLength(210),
                    MinWidth = 145
                };

                GridWeeklyScores.Columns.Add(col);
            }

            var totalStyle = new Style(typeof(TextBlock));
            totalStyle.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Center));
            totalStyle.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
            totalStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));
            totalStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(4, 120, 87))));

            GridWeeklyScores.Columns.Add(new DataGridTextColumn
            {
                Header = "مجموع الورقة\n(من 100)",
                Binding = new Binding("RawTotalDisplay"),
                ElementStyle = totalStyle,
                IsReadOnly = true,
                Width = 105,
                MinWidth = 95
            });


            foreach (var row in _activeSheet.EmployeeRows)
            {
                row.PropertyChanged -= EmployeeRow_PropertyChanged;
                row.PropertyChanged += EmployeeRow_PropertyChanged;
            }

            GridWeeklyScores.ItemsSource = null;
            if (HasActiveEmployeeSearch)
            {
                var filtered = GetFilteredSheetRows(_activeSheet);
                GridWeeklyScores.ItemsSource = new System.Collections.ObjectModel.ObservableCollection<WeeklyScoreRowViewModel>(filtered);
            }
            else
            {
                GridWeeklyScores.ItemsSource = _activeSheet.EmployeeRows;
            }
        }

        private void EmployeeRow_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(WeeklyScoreRowViewModel.RawTotalOutOf100) ||
                e.PropertyName == nameof(WeeklyScoreRowViewModel.HasAnyEmptyCriteria) ||
                e.PropertyName == nameof(WeeklyScoreRowViewModel.IsCompletelyEmpty))
            {
                UpdateSheetAverageBadge();
            }
        }

        private void GridWeeklyScores_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.IsRepeat && ScoreGridNavigationHelper.IsDigitKey(e.Key))
            {
                e.Handled = true;
            }
        }

        private void GridWeeklyScores_BeginningEdit(object sender, DataGridBeginningEditEventArgs e)
        {
            if (_isReadOnlyMode || _currentWorkspace == null || _currentWorkspace.IsMonthLocked || !_currentWorkspace.CanBeModified)
            {
                e.Cancel = true;
            }
        }

        private void GridWeeklyScores_PreparingCellForEdit(object sender, DataGridPreparingCellForEditEventArgs e)
        {
            if (_activeSheet == null || _isReadOnlyMode || _currentWorkspace == null || _currentWorkspace.IsMonthLocked) return;

            ScoreGridNavigationHelper.AttachEditorHandlers(
                GridWeeklyScores,
                e,
                FirstCriteriaColIndex,
                _activeSheet.CriteriaColumns.Count,
                () => _isHorizontalAdvance,
                UpdateSheetAverageBadge);
        }

        private void GridWeeklyScores_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(UpdateSheetAverageBadge), System.Windows.Threading.DispatcherPriority.Background);
        }

        private void UpdateSheetAverageBadge()
        {
            if (_activeSheet == null || _activeSheet.EmployeeRows.Count == 0)
            {
                TxtSheetAverageBadge.Text = "متوسط درجات الورقة: 0 / 100";
                UpdateMissingScoresNotification();
                return;
            }

            var completedRows = _activeSheet.EmployeeRows.Where(r => !r.HasAnyEmptyCriteria).ToList();
            decimal avg = completedRows.Count == 0 ? 0m : completedRows.Average(r => r.RawTotalOutOf100);
            TxtSheetAverageBadge.Text = $"المكتملون بالورقة: {completedRows.Count} من {_activeSheet.EmployeeRows.Count}  |  متوسط الدرجات: {avg:0.##} من 100";
            UpdateMissingScoresNotification();
        }

        private void UpdateMissingScoresNotification()
        {
            if (_currentWorkspace == null || BtnMissingScoresAlert == null)
            {
                if (BtnMissingScoresAlert != null)
                    BtnMissingScoresAlert.Visibility = Visibility.Collapsed;
                return;
            }

            if (_currentWorkspace.IsMonthLocked)
            {
                BtnMissingScoresAlert.Visibility = Visibility.Collapsed;
                foreach (var child in StackSheetTabs.Children)
                {
                    if (child is Button btn && btn.Tag is WeeklyEntrySheetModel sheet)
                    {
                        btn.Content = $"📄  {sheet.SheetName} ({sheet.TargetCategoryName}) [{sheet.EmployeeRows.Count} موظف]";
                    }
                }
                RefreshSearchUiAndSheetTabBadges();
                return;
            }

            int totalEmps = _currentWorkspace.Sheets.Sum(s => s.EmployeeRows.Count);
            int totalMissing = _currentWorkspace.Sheets.Sum(s => s.EmployeeRows.Count(r => r.HasAnyEmptyCriteria));
            int activeMissing = _activeSheet?.EmployeeRows.Count(r => r.HasAnyEmptyCriteria) ?? 0;

            BtnMissingScoresAlert.Visibility = totalEmps > 0 ? Visibility.Visible : Visibility.Collapsed;

            if (totalMissing > 0)
            {
                BtnMissingScoresAlert.Background = new SolidColorBrush(Color.FromRgb(254, 242, 242));
                BtnMissingScoresAlert.BorderBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                BtnMissingScoresAlert.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));
                bool canOneClickResume = _isReadOnlyMode
                    && !_currentWorkspace.IsMonthLocked
                    && _currentWorkspace.RecordID > 0
                    && _currentWorkspace.CanBeModified
                    && CanUpdate;

                string actionSuffix = canOneClickResume
                    ? "اضغط لتفعيل التعديل والانتقال للموظف ⬇"
                    : "اضغط للانتقال للموظف ⬇";

                BtnMissingScoresAlert.Content = _currentWorkspace.Sheets.Count > 1
                    ? $"⚠ لم يكتمل تقييم ({totalMissing}) موظف ({activeMissing} في هذه الورقة) — {actionSuffix}"
                    : $"⚠ لم يكتمل تقييم ({totalMissing}) موظف — {actionSuffix}";
            }
            else
            {
                BtnMissingScoresAlert.Background = new SolidColorBrush(Color.FromRgb(236, 253, 245));
                BtnMissingScoresAlert.BorderBrush = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                BtnMissingScoresAlert.Foreground = new SolidColorBrush(Color.FromRgb(4, 120, 87));
                BtnMissingScoresAlert.Content = $"✔ تم إدخال التقييم لجميع الموظفين ({totalEmps} / {totalEmps})";
            }

            foreach (var child in StackSheetTabs.Children)
            {
                if (child is Button btn && btn.Tag is WeeklyEntrySheetModel sheet)
                {
                    int sheetMissing = sheet.EmployeeRows.Count(r => r.HasAnyEmptyCriteria);
                    btn.Content = sheetMissing > 0
                        ? $"📄  {sheet.SheetName} ({sheet.TargetCategoryName}) [{sheet.EmployeeRows.Count} موظف | ⚠ {sheetMissing} فارغ]"
                        : $"📄  {sheet.SheetName} ({sheet.TargetCategoryName}) [{sheet.EmployeeRows.Count} موظف ✔]";
                }
            }

            RefreshSearchUiAndSheetTabBadges();
        }

        private void BtnMissingScoresAlert_Click(object sender, RoutedEventArgs e)
        {
            if (_currentWorkspace == null || _currentWorkspace.IsMonthLocked) return;

            int totalMissing = _currentWorkspace.Sheets.Sum(s => s.EmployeeRows.Count(r => r.HasAnyEmptyCriteria));
            bool canOneClickResume = _isReadOnlyMode
                && totalMissing > 0
                && !_currentWorkspace.IsMonthLocked
                && _currentWorkspace.RecordID > 0
                && _currentWorkspace.CanBeModified
                && CanUpdate;

            if (canOneClickResume)
            {
                _isReadOnlyMode = false;
                if (_activeSheet != null)
                {
                    ActivateSheet(_activeSheet);
                }
                NavigateToNextMissingEmployee(startFromFirst: true);
                return;
            }

            NavigateToNextMissingEmployee(startFromFirst: false);
        }

        private void NavigateToNextMissingEmployee(bool startFromFirst)
        {
            if (_currentWorkspace == null || _currentWorkspace.Sheets.Count == 0)
                return;

            GridWeeklyScores.CommitEdit(DataGridEditingUnit.Cell, true);
            GridWeeklyScores.CommitEdit(DataGridEditingUnit.Row, true);

            WeeklyEntrySheetModel? targetSheet = null;
            WeeklyScoreRowViewModel? targetEmp = null;

            int activeSheetIdx = _activeSheet != null ? _currentWorkspace.Sheets.IndexOf(_activeSheet) : 0;
            if (activeSheetIdx < 0) activeSheetIdx = 0;

            int currentRowIdx = -1;
            if (!startFromFirst && _activeSheet != null && GridWeeklyScores.SelectedItem is WeeklyScoreRowViewModel selectedRow)
            {
                currentRowIdx = _activeSheet.EmployeeRows.IndexOf(selectedRow);
            }

            // 1. البحث في الورقة الحالية بعد الموظف المحدد حالياً
            var startSheet = _currentWorkspace.Sheets[activeSheetIdx];
            for (int i = currentRowIdx + 1; i < startSheet.EmployeeRows.Count; i++)
            {
                if (startSheet.EmployeeRows[i].HasAnyEmptyCriteria)
                {
                    targetSheet = startSheet;
                    targetEmp = startSheet.EmployeeRows[i];
                    break;
                }
            }

            // 2. البحث في بقية أوراق القالب
            if (targetEmp == null)
            {
                for (int offset = 1; offset < _currentWorkspace.Sheets.Count; offset++)
                {
                    var sh = _currentWorkspace.Sheets[(activeSheetIdx + offset) % _currentWorkspace.Sheets.Count];
                    var found = sh.EmployeeRows.FirstOrDefault(r => r.HasAnyEmptyCriteria);
                    if (found != null)
                    {
                        targetSheet = sh;
                        targetEmp = found;
                        break;
                    }
                }
            }

            // 3. العودة لبداية الورقة الحالية إذا كان الموظف الفارغ قبل الموضع الحالي
            if (targetEmp == null && currentRowIdx >= 0)
            {
                for (int i = 0; i <= currentRowIdx && i < startSheet.EmployeeRows.Count; i++)
                {
                    if (startSheet.EmployeeRows[i].HasAnyEmptyCriteria)
                    {
                        targetSheet = startSheet;
                        targetEmp = startSheet.EmployeeRows[i];
                        break;
                    }
                }
            }

            if (targetSheet == null || targetEmp == null)
            {
                MessageBox.Show(
                    "✔ تم إدخال التقييم لجميع الموظفين في كافة أوراق القالب بنجاح!",
                    "التقييم مكتمل",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            if (HasActiveEmployeeSearch && !RowMatchesSearchTokens(targetEmp, GetNormalizedSearchTokens()))
            {
                ClearEmployeeSearch(suppressRefresh: false);
            }

            if (!ReferenceEquals(targetSheet, _activeSheet))
            {
                ActivateSheet(targetSheet);
            }

            int critIdx = targetEmp.FirstEmptyCriteriaIndex;
            if (critIdx < 0) critIdx = 0;
            int targetGridColIndex = FirstCriteriaColIndex + critIdx;

            bool canEditNow = !_isReadOnlyMode && (_currentWorkspace.RecordID > 0
                ? (CanUpdate && _currentWorkspace.CanBeModified)
                : CanInsert);

            var empToFocus = targetEmp;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ScoreGridNavigationHelper.FocusAndEditCell(GridWeeklyScores, empToFocus, targetGridColIndex, beginEdit: canEditNow);
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private async void BtnImportBulkMultiMonthExcel_Click(object sender, RoutedEventArgs e)
        {
            if (!IsAdmin)
            {
                MessageBox.Show("عذراً، ميزة سحب التقييمات المجمعة لجميع المقيمين مخصصة لمدير النظام فقط.", "تنبيه صلاحيات", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!CanInsert && !CanUpdate)
            {
                MessageBox.Show("عذراً، لا تملك صلاحية إضافة أو تعديل درجات التقييم.", "تنبيه صلاحيات", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            int targetYear = CmbYear.SelectedItem is int y ? y : DateTime.Now.Year;

            var ofd = new OpenFileDialog
            {
                Title = $"اختر ملف الإكسل المجمع لتقييمات الأشهر (7 و 8 و 9 و 10) لعام {targetYear} م",
                Filter = "Excel Workbook (*.xlsx)|*.xlsx"
            };

            if (ofd.ShowDialog() == true)
            {
                BtnImportBulkMultiMonthExcel.IsEnabled = false;
                string originalText = BtnImportBulkMultiMonthExcel.Content?.ToString() ?? "📦 سحب التقييمات المجمعة";
                BtnImportBulkMultiMonthExcel.Content = "⏳ جاري سحب وحفظ تقييمات جميع الأشهر والمقيمين...";
                SetImportLoadingOverlay(
                    true,
                    "جاري سحب وحفظ التقييمات المجمعة من Excel...",
                    "يتم قراءة ومطابقة وحفظ درجات جميع الأشهر والمقيمين في قاعدة البيانات...");

                (bool isSuccess, string summaryMessage) result;
                try
                {
                    result = await _service.ImportBulkMultiMonthEvaluationsFromExcelAsync(ofd.FileName, targetYear);
                }
                finally
                {
                    SetImportLoadingOverlay(false);
                    BtnImportBulkMultiMonthExcel.Content = originalText;
                    BtnImportBulkMultiMonthExcel.IsEnabled = true;
                }

                var (isSuccess, summaryMessage) = result;

                MessageBox.Show(
                    summaryMessage,
                    isSuccess ? "تقرير سحب التقييمات المجمعة" : "تنبيه سحب التقييمات",
                    MessageBoxButton.OK,
                    isSuccess ? MessageBoxImage.Information : MessageBoxImage.Warning);

                if (isSuccess)
                {
                    _hasUnsavedChanges = false;
                    await LoadSelectedMonthWorkspaceAsync();
                }
            }
        }

        private void SetImportLoadingOverlay(bool isVisible, string? title = null, string? subtitle = null)
        {
            if (ImportLoadingOverlay == null) return;
            if (!string.IsNullOrWhiteSpace(title) && TxtImportLoadingTitle != null)
                TxtImportLoadingTitle.Text = title;
            if (!string.IsNullOrWhiteSpace(subtitle) && TxtImportLoadingSubtitle != null)
                TxtImportLoadingSubtitle.Text = subtitle;

            ImportLoadingOverlay.Visibility = isVisible ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void BtnImportScoresExcel_Click(object sender, RoutedEventArgs e)
        {
            if (_currentWorkspace == null || _isReadOnlyMode) return;

            var ofd = new OpenFileDialog
            {
                Title = "اختر ملف إكسل الدرجات الشهري المستخرج من القالب",
                Filter = "Excel Workbook (*.xlsx)|*.xlsx"
            };

            if (ofd.ShowDialog() != true)
                return;

            string selectedPath = ofd.FileName;
            var workspace = _currentWorkspace;

            BtnImportScoresExcel.IsEnabled = false;
            BtnSaveMonthlyEvaluation.IsEnabled = false;
            SetImportLoadingOverlay(
                true,
                "جاري فحص بيانات ملف الإكسل...",
                "يتم التحقق من اسم المقيم والشهر داخل الملف قبل بدء المطابقة.");

            try
            {
                var (fileYear, fileMonth, rawPeriod, fileEvaluator) = await Task.Run(() =>
                    TemplateExcelExportService.TryReadExcelTemplateMetadata(selectedPath));

                var preWarnings = new List<string>();
                if (!string.IsNullOrWhiteSpace(fileEvaluator) &&
                    !TemplateExcelExportService.AreEvaluatorNamesEquivalent(fileEvaluator, workspace.EvaluatorName))
                {
                    preWarnings.Add(
                        $"• اختلاف اسم المقيم:\n" +
                        $"   - المقيم المسجل في الملف: ({fileEvaluator})\n" +
                        $"   - المقيم المفتوح حالياً: ({workspace.EvaluatorName})");
                }

                if ((fileMonth.HasValue && fileMonth.Value != workspace.EvalMonth) ||
                    (fileYear.HasValue && fileYear.Value != workspace.EvalYear))
                {
                    string wsMonthName = IncentiveCalculatorService.GetArabicMonthName(workspace.EvalMonth);
                    string filePeriodDesc = fileMonth.HasValue
                        ? $"شهر {IncentiveCalculatorService.GetArabicMonthName(fileMonth.Value)} {fileYear ?? workspace.EvalYear} م"
                        : rawPeriod;
                    preWarnings.Add(
                        $"• اختلاف الشهر/السنة:\n" +
                        $"   - الفترة المسجلة في الملف: ({filePeriodDesc})\n" +
                        $"   - الفترة المفتوحة حالياً: (شهر {wsMonthName} {workspace.EvalYear} م)");
                }

                if (preWarnings.Count > 0)
                {
                    SetImportLoadingOverlay(false);
                    var mismatchConfirm = MessageBox.Show(
                        "⚠ تحذير قبل سحب التقييمات من ملف الإكسل:\n\n" +
                        string.Join("\n\n", preWarnings) + "\n\n" +
                        "هل أنت متأكد أنك تريد المتابعة ومحاولة سحب الدرجات من هذا الملف داخل الاستمارة المفتوحة حالياً؟",
                        "تنبيه اختلاف بيانات قالب الإكسل",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning,
                        MessageBoxResult.No);

                    if (mismatchConfirm != MessageBoxResult.Yes)
                        return;
                }

                SetImportLoadingOverlay(
                    true,
                    "جاري استيراد ومطابقة التقييمات من Excel...",
                    "يتم مطابقة أسماء الأوراق، وأعمدة مبادئ التقييم (الصف 4)، وأسماء الموظفين حرفياً...");

                var importResult = await Task.Run(() =>
                    TemplateExcelExportService.ParseAndMatchExcelScores(workspace, selectedPath));

                if (importResult.IsSuccess && importResult.PendingUpdates.Count > 0)
                {
                    TemplateExcelExportService.ApplyParsedImportUpdates(importResult);
                    MarkScoresDirty();
                    GridWeeklyScores.Items.Refresh();
                    UpdateSheetAverageBadge();
                }

                SetImportLoadingOverlay(false);

                var reportDlg = new ExcelImportReportDialog(
                    importResult,
                    workspace.EvaluatorName,
                    workspace.EvalYear,
                    workspace.EvalMonth)
                {
                    Owner = Window.GetWindow(this)
                };
                reportDlg.ShowDialog();
            }
            catch (Exception ex)
            {
                SetImportLoadingOverlay(false);
                MessageBox.Show($"حدث خطأ أثناء استيراد ملف الإكسل:\n{ex.Message}", "خطأ استيراد", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetImportLoadingOverlay(false);
                BtnImportScoresExcel.IsEnabled = !_isReadOnlyMode;
                BtnSaveMonthlyEvaluation.IsEnabled = !_isReadOnlyMode;
            }
        }
        private void BtnFillFullMarksAll_Click(object sender, RoutedEventArgs e)
        {
            if (_activeSheet == null || _isReadOnlyMode) return;

            if (HasActiveEmployeeSearch)
            {
                var confirmAll = MessageBox.Show(
                    $"تنبيه: البحث عن موظف مفعل حالياً.\n\n" +
                    $"• هذا الزر يمنح الدرجة الكاملة لجميع موظفي الورقة بالكامل ({_activeSheet.EmployeeRows.Count} موظف).\n" +
                    "• لمنح الموظف المحدد فقط استخدم زر (✔ الدرجة الكاملة للمحددين).\n\n" +
                    "هل تريد المتابعة ومنح الدرجة الكاملة لجميع موظفي الورقة؟",
                    "تأكيد تعبئة الورقة كاملة",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question,
                    MessageBoxResult.No);

                if (confirmAll != MessageBoxResult.Yes)
                    return;
            }

            foreach (var emp in _activeSheet.EmployeeRows)
            {
                emp.FillFullMarks();
            }

            GridWeeklyScores.Items.Refresh();
            UpdateSheetAverageBadge();
        }

        private void BtnFillFullMarksSelected_Click(object sender, RoutedEventArgs e)
        {
            if (_activeSheet == null || _isReadOnlyMode) return;

            var selectedRows = GridWeeklyScores.SelectedItems.Cast<WeeklyScoreRowViewModel>().ToList();
            if (selectedRows.Count == 0)
            {
                MessageBox.Show("يرجى تحديد موظف واحد أو أكثر من الجدول (بالماوس أو Ctrl أو Shift) لمنحهم الدرجة الكاملة.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            foreach (var emp in selectedRows)
            {
                emp.FillFullMarks();
            }

            GridWeeklyScores.Items.Refresh();
            UpdateSheetAverageBadge();
        }

        private void BtnClearMarksZero_Click(object sender, RoutedEventArgs e)
        {
            if (_activeSheet == null || _isReadOnlyMode) return;

            GridWeeklyScores.CommitEdit(DataGridEditingUnit.Cell, true);
            GridWeeklyScores.CommitEdit(DataGridEditingUnit.Row, true);

            var confirm = MessageBox.Show(
                $"هل أنت متأكد من إعادة تهيئة الورقة الحالية ({_activeSheet.SheetName})؟\n\n" +
                "• سيتم مسح جميع الدرجات المدخلة في هذه الورقة وإعادتها فارغة لإدخالها من جديد.\n" +
                "• لن يُعتمد هذا التغيير نهائياً في قاعدة البيانات إلا بعد الضغط على زر الحفظ.",
                "تأكيد إعادة تهيئة الورقة",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);

            if (confirm != MessageBoxResult.Yes) return;

            foreach (var emp in _activeSheet.EmployeeRows)
            {
                emp.ClearMarksToEmpty();
            }

            GridWeeklyScores.Items.Refresh();
            UpdateSheetAverageBadge();
        }

        private void RebuildBottomSheetTabsBar()
        {
            StackSheetTabs.Children.Clear();
            if (_currentWorkspace == null) return;

            foreach (var sheet in _currentWorkspace.Sheets)
            {
                bool isCurrent = ReferenceEquals(sheet, _activeSheet);

                var tabBtn = new Button
                {
                    Content = $"📄  {sheet.SheetName} ({sheet.TargetCategoryName}) [{sheet.EmployeeRows.Count} موظف]",
                    Height = 34,
                    Padding = new Thickness(14, 0, 14, 0),
                    Margin = new Thickness(0, 0, 8, 0),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    FontWeight = FontWeights.Bold,
                    FontSize = 12.5,
                    Background = isCurrent
                        ? new SolidColorBrush(Color.FromRgb(37, 99, 235))
                        : new SolidColorBrush(Color.FromRgb(255, 255, 255)),
                    Foreground = isCurrent
                        ? Brushes.White
                        : new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                    BorderBrush = isCurrent
                        ? new SolidColorBrush(Color.FromRgb(29, 78, 216))
                        : new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                    BorderThickness = new Thickness(1.5)
                };

                tabBtn.Tag = sheet;
                var capturedSheet = sheet;
                tabBtn.Click += (_, _) => ActivateSheet(capturedSheet);

                StackSheetTabs.Children.Add(tabBtn);
            }
        }

        private async Task<bool> SaveMonthlyEvaluationCoreAsync(
            bool promptForPartialIfIncomplete,
            bool reloadAfterSave,
            bool showSuccessDialog)
        {
            if (_currentWorkspace == null || _isReadOnlyMode)
                return false;

            GridWeeklyScores.CommitEdit(DataGridEditingUnit.Cell, true);
            GridWeeklyScores.CommitEdit(DataGridEditingUnit.Row, true);

            int missingCount = _currentWorkspace.Sheets.Sum(s => s.EmployeeRows.Count(r => r.HasAnyEmptyCriteria));
            if (promptForPartialIfIncomplete && missingCount > 0)
            {
                var choice = MessageBox.Show(
                    $"⚠ تنبيه: يوجد ({missingCount}) موظف لم يكتمل إدخال تقييمهم بعد (لديهم خلايا فارغة).\n\n" +
                    "• اضغط (نعم) للحفظ الجزئي الآن — ستبقى خلاياهم فارغة باللون الأصفر لإكمالها في أي وقت، ولن يدخلوا في التقرير النهائي حتى تكتمل درجاتهم.\n" +
                    "• اضغط (لا) للانتقال مباشرة إلى أول موظف غير مكتمل لإدخال درجاته الآن.\n" +
                    "• اضغط (إلغاء) للتراجع والبقاء في الصفحة.",
                    "تأكيد الحفظ الجزئي للتقييم",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question);

                if (choice == MessageBoxResult.No)
                {
                    NavigateToNextMissingEmployee(startFromFirst: true);
                    return false;
                }
                if (choice != MessageBoxResult.Yes)
                {
                    return false;
                }
            }

            bool isSuccess;
            string message;
            int savedRecordId;
            BtnSaveMonthlyEvaluation.IsEnabled = false;
            try
            {
                (isSuccess, message, savedRecordId) = await _service.SaveMonthlyEvaluationAsync(_currentWorkspace, "ScoreEntry");
            }
            finally
            {
                BtnSaveMonthlyEvaluation.IsEnabled = !_isReadOnlyMode;
            }

            if (isSuccess && savedRecordId > 0)
            {
                _hasUnsavedChanges = false;
                UpdateSaveButtonDirtyLabel();
                if (showSuccessDialog)
                {
                    MessageBox.Show(message, "تم حفظ التقييم الشهري", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                if (reloadAfterSave)
                {
                    await LoadSelectedMonthWorkspaceAsync();
                }
                return true;
            }

            MessageBox.Show(message, "تنبيه التحقق من التقييم", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        private async void BtnSaveMonthlyEvaluation_Click(object sender, RoutedEventArgs e)
        {
            await SaveMonthlyEvaluationCoreAsync(
                promptForPartialIfIncomplete: true,
                reloadAfterSave: true,
                showSuccessDialog: true);
        }

        private async void BtnDeleteMonthlyEvaluation_Click(object sender, RoutedEventArgs e)
        {
            if (!IsAdmin)
            {
                MessageBox.Show(
                    "عذراً، ميزة حذف تقييمات الشهر المحفوظة مخصصة لحساب مدير النظام العام (Admin) فقط.",
                    "تنبيه صلاحيات",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            if (_currentWorkspace == null || _currentWorkspace.RecordID <= 0)
                return;

            if (_currentWorkspace.IsMonthLocked)
            {
                MessageBox.Show(
                    "لا يمكن حذف تقييمات هذا الشهر لأنه معتمد ومغلق نهائياً.",
                    "شهر مغلق",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            try
            {
                GridWeeklyScores.CommitEdit(DataGridEditingUnit.Cell, true);
                GridWeeklyScores.CommitEdit(DataGridEditingUnit.Row, true);
            }
            catch { }

            string monthName = IncentiveCalculatorService.GetArabicMonthName(_currentWorkspace.EvalMonth);
            var confirm = MessageBox.Show(
                $"⚠ هل أنت متأكد من حذف تقييمات المقيم ({_currentWorkspace.EvaluatorName}) لشهر ({monthName} {_currentWorkspace.EvalYear} م) بالكامل؟\n\n" +
                "• سيتم حذف جميع درجات هذا السجل نهائياً وإزالته من شاشة (6. سجل التقييمات والأرشيف).\n" +
                "• سيعود القالب فوراً إلى حالة (✔ شهر جديد متاح للإدخال).",
                "تأكيد حذف تقييمات الشهر (Admin)",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);

            if (confirm != MessageBoxResult.Yes)
                return;

            BtnDeleteMonthlyEvaluation.IsEnabled = false;
            (bool isSuccess, string message) result;
            try
            {
                result = await _service.DeleteMonthlyEvaluationRecordAsync(_currentWorkspace.RecordID);
            }
            finally
            {
                BtnDeleteMonthlyEvaluation.IsEnabled = true;
            }

            if (result.isSuccess)
            {
                _hasUnsavedChanges = false;
                UpdateSaveButtonDirtyLabel();
                await LoadSelectedMonthWorkspaceAsync();
                MessageBox.Show(result.message, "تم حذف تقييمات الشهر", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                MessageBox.Show(result.message, "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        // =====================================================================
        // البحث السريع عن الموظفين عبر جميع أوراق القالب
        // =====================================================================
        private bool HasActiveEmployeeSearch =>
            TxtSearchEmployee != null && !string.IsNullOrWhiteSpace(TxtSearchEmployee.Text);

        private static string NormalizeArabicSearchText(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;

            var sb = new System.Text.StringBuilder(text.Length);
            foreach (char ch in text.Trim())
            {
                // تجاهل التشكيل والتطويل لمرونة البحث بالأسماء العربية
                if (ch == 'ـ' || (ch >= '\u064B' && ch <= '\u065F') || ch == '\u0670')
                    continue;

                char mapped = ch switch
                {
                    'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                    'ة' => 'ه',
                    'ى' => 'ي',
                    'ؤ' => 'و',
                    'ئ' => 'ي',
                    _ => char.ToLowerInvariant(ch)
                };
                sb.Append(mapped);
            }
            return sb.ToString();
        }

        private string[] GetNormalizedSearchTokens()
        {
            if (TxtSearchEmployee == null || string.IsNullOrWhiteSpace(TxtSearchEmployee.Text))
                return Array.Empty<string>();

            return NormalizeArabicSearchText(TxtSearchEmployee.Text)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }

        private static bool RowMatchesSearchTokens(WeeklyScoreRowViewModel row, string[] tokens)
        {
            if (tokens.Length == 0) return true;

            string haystack = NormalizeArabicSearchText(
                $"{row.EvaluationName} {row.SystemName} {row.BranchName} {row.FullJobDisplay}");

            for (int i = 0; i < tokens.Length; i++)
            {
                if (!haystack.Contains(tokens[i], StringComparison.Ordinal))
                    return false;
            }
            return true;
        }

        private List<WeeklyScoreRowViewModel> GetFilteredSheetRows(WeeklyEntrySheetModel sheet)
        {
            var tokens = GetNormalizedSearchTokens();
            if (tokens.Length == 0)
                return sheet.EmployeeRows.ToList();

            return sheet.EmployeeRows.Where(r => RowMatchesSearchTokens(r, tokens)).ToList();
        }

        private string BuildBaseSheetTabTitle(WeeklyEntrySheetModel sheet)
        {
            if (_currentWorkspace != null && _currentWorkspace.IsMonthLocked)
            {
                return $"📄  {sheet.SheetName} ({sheet.TargetCategoryName}) [{sheet.EmployeeRows.Count} موظف]";
            }

            int sheetMissing = sheet.EmployeeRows.Count(r => r.HasAnyEmptyCriteria);
            return sheetMissing > 0
                ? $"📄  {sheet.SheetName} ({sheet.TargetCategoryName}) [{sheet.EmployeeRows.Count} موظف | ⚠ {sheetMissing} فارغ]"
                : $"📄  {sheet.SheetName} ({sheet.TargetCategoryName}) [{sheet.EmployeeRows.Count} موظف ✔]";
        }

        private void RefreshSearchUiAndSheetTabBadges()
        {
            if (TxtSearchEmployee == null) return;

            bool hasQuery = !string.IsNullOrWhiteSpace(TxtSearchEmployee.Text);
            if (TxtSearchEmployeePlaceholder != null)
                TxtSearchEmployeePlaceholder.Visibility = string.IsNullOrEmpty(TxtSearchEmployee.Text) ? Visibility.Visible : Visibility.Collapsed;
            if (BtnClearEmployeeSearch != null)
                BtnClearEmployeeSearch.Visibility = hasQuery ? Visibility.Visible : Visibility.Collapsed;

            if (!hasQuery || _currentWorkspace == null)
            {
                if (BadgeSearchMatches != null) BadgeSearchMatches.Visibility = Visibility.Collapsed;
                if (BtnNextSearchMatch != null) BtnNextSearchMatch.Visibility = Visibility.Collapsed;

                foreach (var child in StackSheetTabs.Children)
                {
                    if (child is Button btn && btn.Tag is WeeklyEntrySheetModel sheet)
                    {
                        bool isCurrent = ReferenceEquals(sheet, _activeSheet);
                        btn.Content = BuildBaseSheetTabTitle(sheet);
                        btn.Background = isCurrent
                            ? new SolidColorBrush(Color.FromRgb(37, 99, 235))
                            : new SolidColorBrush(Color.FromRgb(255, 255, 255));
                        btn.Foreground = isCurrent
                            ? Brushes.White
                            : new SolidColorBrush(Color.FromRgb(30, 41, 59));
                        btn.BorderBrush = isCurrent
                            ? new SolidColorBrush(Color.FromRgb(29, 78, 216))
                            : new SolidColorBrush(Color.FromRgb(148, 163, 184));
                    }
                }
                return;
            }

            var tokens = GetNormalizedSearchTokens();
            int totalMatches = 0;
            int matchingSheetsCount = 0;
            int activeSheetMatches = 0;

            foreach (var sh in _currentWorkspace.Sheets)
            {
                int cnt = sh.EmployeeRows.Count(r => RowMatchesSearchTokens(r, tokens));
                totalMatches += cnt;
                if (cnt > 0) matchingSheetsCount++;
                if (ReferenceEquals(sh, _activeSheet)) activeSheetMatches = cnt;
            }

            foreach (var child in StackSheetTabs.Children)
            {
                if (child is Button btn && btn.Tag is WeeklyEntrySheetModel sheet)
                {
                    bool isCurrent = ReferenceEquals(sheet, _activeSheet);
                    int cnt = sheet.EmployeeRows.Count(r => RowMatchesSearchTokens(r, tokens));
                    btn.Content = $"{BuildBaseSheetTabTitle(sheet)}  —  🔍 {cnt} مطابق";

                    if (isCurrent)
                    {
                        btn.Background = new SolidColorBrush(Color.FromRgb(37, 99, 235));
                        btn.Foreground = Brushes.White;
                        btn.BorderBrush = new SolidColorBrush(Color.FromRgb(29, 78, 216));
                    }
                    else if (cnt > 0)
                    {
                        btn.Background = new SolidColorBrush(Color.FromRgb(238, 242, 255));
                        btn.Foreground = new SolidColorBrush(Color.FromRgb(49, 46, 129));
                        btn.BorderBrush = new SolidColorBrush(Color.FromRgb(99, 102, 241));
                    }
                    else
                    {
                        btn.Background = new SolidColorBrush(Color.FromRgb(248, 250, 252));
                        btn.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
                        btn.BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225));
                    }
                }
            }

            if (BadgeSearchMatches != null && TxtSearchMatchesInfo != null)
            {
                BadgeSearchMatches.Visibility = Visibility.Visible;
                if (totalMatches == 0)
                {
                    BadgeSearchMatches.Background = new SolidColorBrush(Color.FromRgb(254, 242, 242));
                    BadgeSearchMatches.BorderBrush = new SolidColorBrush(Color.FromRgb(252, 165, 165));
                    TxtSearchMatchesInfo.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));
                    TxtSearchMatchesInfo.Text = "⚠ لا يوجد موظف مطابق في أي ورقة";
                }
                else
                {
                    BadgeSearchMatches.Background = new SolidColorBrush(Color.FromRgb(236, 253, 245));
                    BadgeSearchMatches.BorderBrush = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                    TxtSearchMatchesInfo.Foreground = new SolidColorBrush(Color.FromRgb(4, 120, 87));
                    TxtSearchMatchesInfo.Text = _currentWorkspace.Sheets.Count > 1
                        ? $"✔ النتائج: {totalMatches} في ({matchingSheetsCount}) أوراق  |  بهذه الورقة: {activeSheetMatches}"
                        : $"✔ النتائج المطابقة: {totalMatches} موظف";
                }
            }

            if (BtnNextSearchMatch != null)
            {
                BtnNextSearchMatch.Visibility = totalMatches > 1 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void ClearEmployeeSearch(bool suppressRefresh)
        {
            if (TxtSearchEmployee == null) return;

            var selectedRow = GridWeeklyScores?.SelectedItem as WeeklyScoreRowViewModel;

            _isSuppressingSearchEvents = true;
            TxtSearchEmployee.Text = string.Empty;
            _isSuppressingSearchEvents = false;

            if (TxtSearchEmployeePlaceholder != null)
                TxtSearchEmployeePlaceholder.Visibility = Visibility.Visible;
            if (BtnClearEmployeeSearch != null)
                BtnClearEmployeeSearch.Visibility = Visibility.Collapsed;
            if (BtnNextSearchMatch != null)
                BtnNextSearchMatch.Visibility = Visibility.Collapsed;
            if (BadgeSearchMatches != null)
                BadgeSearchMatches.Visibility = Visibility.Collapsed;

            if (!suppressRefresh && _activeSheet != null && GridWeeklyScores != null)
            {
                try
                {
                    GridWeeklyScores.CommitEdit(DataGridEditingUnit.Cell, true);
                    GridWeeklyScores.CommitEdit(DataGridEditingUnit.Row, true);
                }
                catch { }

                GridWeeklyScores.ItemsSource = null;
                GridWeeklyScores.ItemsSource = _activeSheet.EmployeeRows;
                UpdateMissingScoresNotification();

                if (selectedRow != null && _activeSheet.EmployeeRows.Contains(selectedRow))
                {
                    GridWeeklyScores.SelectedItem = selectedRow;
                    GridWeeklyScores.ScrollIntoView(selectedRow);
                }
            }
        }

        private void TxtSearchEmployee_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (TxtSearchEmployeePlaceholder != null)
                TxtSearchEmployeePlaceholder.Visibility = string.IsNullOrEmpty(TxtSearchEmployee.Text) ? Visibility.Visible : Visibility.Collapsed;
            if (BtnClearEmployeeSearch != null)
                BtnClearEmployeeSearch.Visibility = string.IsNullOrWhiteSpace(TxtSearchEmployee.Text) ? Visibility.Collapsed : Visibility.Visible;

            if (_isSuppressingSearchEvents) return;

            try
            {
                GridWeeklyScores.CommitEdit(DataGridEditingUnit.Cell, true);
                GridWeeklyScores.CommitEdit(DataGridEditingUnit.Row, true);
            }
            catch { }

            if (_currentWorkspace == null || _activeSheet == null)
            {
                RefreshSearchUiAndSheetTabBadges();
                return;
            }

            if (!HasActiveEmployeeSearch)
            {
                var prevSelected = GridWeeklyScores.SelectedItem as WeeklyScoreRowViewModel;
                GridWeeklyScores.ItemsSource = null;
                GridWeeklyScores.ItemsSource = _activeSheet.EmployeeRows;
                UpdateMissingScoresNotification();

                if (prevSelected != null && _activeSheet.EmployeeRows.Contains(prevSelected))
                {
                    GridWeeklyScores.SelectedItem = prevSelected;
                    GridWeeklyScores.ScrollIntoView(prevSelected);
                }
                return;
            }

            var tokens = GetNormalizedSearchTokens();
            var activeMatches = _activeSheet.EmployeeRows.Where(r => RowMatchesSearchTokens(r, tokens)).ToList();

            if (activeMatches.Count == 0)
            {
                var firstMatchingSheet = _currentWorkspace.Sheets
                    .FirstOrDefault(s => s.EmployeeRows.Any(r => RowMatchesSearchTokens(r, tokens)));

                if (firstMatchingSheet != null && !ReferenceEquals(firstMatchingSheet, _activeSheet))
                {
                    int caretPos = TxtSearchEmployee.CaretIndex;
                    ActivateSheet(firstMatchingSheet);
                    TxtSearchEmployee.Focus();
                    TxtSearchEmployee.CaretIndex = Math.Min(caretPos, TxtSearchEmployee.Text.Length);
                }
                else
                {
                    GridWeeklyScores.ItemsSource = new System.Collections.ObjectModel.ObservableCollection<WeeklyScoreRowViewModel>(activeMatches);
                    RefreshSearchUiAndSheetTabBadges();
                }
            }
            else
            {
                GridWeeklyScores.ItemsSource = new System.Collections.ObjectModel.ObservableCollection<WeeklyScoreRowViewModel>(activeMatches);
                RefreshSearchUiAndSheetTabBadges();
            }

            if (GridWeeklyScores.Items.Count > 0)
            {
                GridWeeklyScores.SelectedItem = GridWeeklyScores.Items[0];
                GridWeeklyScores.ScrollIntoView(GridWeeklyScores.Items[0]);
            }
        }

        private void NavigateToNextSearchMatch(bool enterEditIfSingleMatch)
        {
            if (_currentWorkspace == null || !HasActiveEmployeeSearch)
                return;

            try
            {
                GridWeeklyScores.CommitEdit(DataGridEditingUnit.Cell, true);
                GridWeeklyScores.CommitEdit(DataGridEditingUnit.Row, true);
            }
            catch { }

            var tokens = GetNormalizedSearchTokens();
            var allMatches = new List<(WeeklyEntrySheetModel Sheet, WeeklyScoreRowViewModel Row)>();
            foreach (var sh in _currentWorkspace.Sheets)
            {
                foreach (var row in sh.EmployeeRows)
                {
                    if (RowMatchesSearchTokens(row, tokens))
                    {
                        allMatches.Add((sh, row));
                    }
                }
            }

            if (allMatches.Count == 0)
                return;

            if (allMatches.Count == 1 && enterEditIfSingleMatch)
            {
                var single = allMatches[0];
                if (!ReferenceEquals(single.Sheet, _activeSheet))
                {
                    ActivateSheet(single.Sheet);
                }

                bool canEditNow = !_isReadOnlyMode
                    && !_currentWorkspace.IsMonthLocked
                    && _currentWorkspace.CanBeModified
                    && (_currentWorkspace.RecordID > 0 ? CanUpdate : CanInsert);

                int critIdx = single.Row.FirstEmptyCriteriaIndex >= 0 ? single.Row.FirstEmptyCriteriaIndex : 0;
                int targetColIdx = FirstCriteriaColIndex + critIdx;

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    ScoreGridNavigationHelper.FocusAndEditCell(GridWeeklyScores, single.Row, targetColIdx, beginEdit: canEditNow);
                }), System.Windows.Threading.DispatcherPriority.Loaded);
                return;
            }

            var currentSelected = GridWeeklyScores.SelectedItem as WeeklyScoreRowViewModel;
            int currentIdx = allMatches.FindIndex(m => ReferenceEquals(m.Sheet, _activeSheet) && ReferenceEquals(m.Row, currentSelected));
            int nextIdx = (currentIdx + 1) % allMatches.Count;
            var nextMatch = allMatches[nextIdx];

            bool keepSearchBoxFocus = TxtSearchEmployee.IsKeyboardFocusWithin;
            int caretPos = TxtSearchEmployee.CaretIndex;

            if (!ReferenceEquals(nextMatch.Sheet, _activeSheet))
            {
                ActivateSheet(nextMatch.Sheet);
                if (keepSearchBoxFocus)
                {
                    TxtSearchEmployee.Focus();
                    TxtSearchEmployee.CaretIndex = Math.Min(caretPos, TxtSearchEmployee.Text.Length);
                }
            }

            GridWeeklyScores.SelectedItems.Clear();
            GridWeeklyScores.SelectedItem = nextMatch.Row;
            GridWeeklyScores.ScrollIntoView(nextMatch.Row);
        }

        private void BtnClearEmployeeSearch_Click(object sender, RoutedEventArgs e)
        {
            ClearEmployeeSearch(suppressRefresh: false);
        }

        private void BtnNextSearchMatch_Click(object sender, RoutedEventArgs e)
        {
            NavigateToNextSearchMatch(enterEditIfSingleMatch: false);
        }

        private void TxtSearchEmployee_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Escape)
            {
                e.Handled = true;
                ClearEmployeeSearch(suppressRefresh: false);
            }
            else if (e.Key == System.Windows.Input.Key.Enter)
            {
                e.Handled = true;
                NavigateToNextSearchMatch(enterEditIfSingleMatch: true);
            }
        }

        private void UserControl_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.F &&
                (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == System.Windows.Input.ModifierKeys.Control)
            {
                if (TxtSearchEmployee != null)
                {
                    e.Handled = true;
                    TxtSearchEmployee.Focus();
                    TxtSearchEmployee.SelectAll();
                }
            }
        }
    }
}












































