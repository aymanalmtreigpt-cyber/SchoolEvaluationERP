using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;

namespace SchoolEvaluationERP.Models
{
    public class MonthOptionItem
    {
        public int MonthNumber { get; set; }
        public string MonthArabicName { get; set; } = string.Empty;
        public string DisplayText => $"{MonthNumber} - {MonthArabicName}";

        public static List<MonthOptionItem> GetAllMonths() => new()
        {
            new() { MonthNumber = 1, MonthArabicName = "يناير" },
            new() { MonthNumber = 2, MonthArabicName = "فبراير" },
            new() { MonthNumber = 3, MonthArabicName = "مارس" },
            new() { MonthNumber = 4, MonthArabicName = "أبريل" },
            new() { MonthNumber = 5, MonthArabicName = "مايو" },
            new() { MonthNumber = 6, MonthArabicName = "يونيو" },
            new() { MonthNumber = 7, MonthArabicName = "يوليو" },
            new() { MonthNumber = 8, MonthArabicName = "أغسطس" },
            new() { MonthNumber = 9, MonthArabicName = "سبتمبر" },
            new() { MonthNumber = 10, MonthArabicName = "أكتوبر" },
            new() { MonthNumber = 11, MonthArabicName = "نوفمبر" },
            new() { MonthNumber = 12, MonthArabicName = "ديسمبر" }
        };
    }

    public class MonthlyRecordStatusDto
    {
        public bool IsAlreadyEntered { get; set; }
        public int? ExistingRecordId { get; set; }
    }

    public class WeeklyScoreRowViewModel : INotifyPropertyChanged
    {
        private int?[] _scores = Array.Empty<int?>();
        private int[] _maxScores = Array.Empty<int>();
        private int[] _criteriaIds = Array.Empty<int>();
        private decimal _balancingDelta;
        private bool _isPercentageBalancingMode;
        private decimal? _explicitPercentageValue;

        public int EmployeeID { get; set; }
        public int RowOrder { get; set; }
        public string EvaluationName { get; set; } = string.Empty;
        public string SystemName { get; set; } = string.Empty;
        public string BranchName { get; set; } = string.Empty;
        public string JobTitle { get; set; } = string.Empty;
        public string JobTypeName { get; set; } = string.Empty;
        public string CategoryName { get; set; } = string.Empty;
        public bool HasIncentive { get; set; } = true;
        public bool IsContinuing { get; set; } = true;
        public decimal EvaluatorWeight { get; set; }

        // خصائص وضع الغياب والتأخير (إدخال عدد الأيام/المرات واحتساب الدرجة بالخصم التدريجي المتساوي)
        public bool IsCountBasedMode { get; set; }
        public int MaxAllowedCount { get; set; } = 3;
        public decimal? DirectCalculatedScoreOverride { get; set; }

        public string FullJobDisplay => string.IsNullOrWhiteSpace(JobTypeName)
            ? JobTitle
            : $"{JobTitle} - {JobTypeName}";

        public string IncentiveBadgeDisplay => HasIncentive ? "بحافز ✔" : "بدون حافز (أداء)";

        public decimal BalancingDelta
        {
            get => _balancingDelta;
            set
            {
                _explicitPercentageValue = null;
                decimal clamped = Math.Clamp(Math.Round(value, 2, MidpointRounding.AwayFromZero), -100m, 100m);
                ApplyBalancingDeltaCore(clamped);
            }
        }

        public bool IsPercentageBalancingMode
        {
            get => _isPercentageBalancingMode;
            set
            {
                if (_isPercentageBalancingMode != value)
                {
                    _isPercentageBalancingMode = value;
                    OnPropertyChanged();
                    NotifyBalancingPresentationChanged();
                }
            }
        }

        public decimal EffectiveBalancingPercentage
        {
            get
            {
                if (_balancingDelta == 0m) return 0m;
                if (_explicitPercentageValue.HasValue)
                    return _explicitPercentageValue.Value;
                decimal baseScore = RawCriteriaSumOutOf100;
                if (baseScore <= 0m) return 0m;
                return Math.Round((_balancingDelta / baseScore) * 100m, 2, MidpointRounding.AwayFromZero);
            }
        }

        public void SetBalancingDegrees(decimal degreesDelta)
        {
            if (HasAnyEmptyCriteria) return;
            _explicitPercentageValue = null;
            decimal clamped = Math.Clamp(Math.Round(degreesDelta, 2, MidpointRounding.AwayFromZero), -100m, 100m);
            ApplyBalancingDeltaCore(clamped);
        }

        public void SetBalancingPercentage(decimal percentageDelta)
        {
            if (HasAnyEmptyCriteria) return;
            decimal clampedPct = Math.Clamp(Math.Round(percentageDelta, 2, MidpointRounding.AwayFromZero), -100m, 100m);
            decimal baseScore = RawCriteriaSumOutOf100;
            if (baseScore <= 0m || clampedPct == 0m)
            {
                _explicitPercentageValue = null;
                ApplyBalancingDeltaCore(0m);
                return;
            }

            decimal computedDelta = Math.Clamp(
                Math.Round(baseScore * (clampedPct / 100m), 2, MidpointRounding.AwayFromZero),
                -100m,
                100m);
            _explicitPercentageValue = computedDelta == 0m ? null : clampedPct;
            ApplyBalancingDeltaCore(computedDelta);
        }

        public void ResetBalancingToZero()
        {
            _explicitPercentageValue = null;
            ApplyBalancingDeltaCore(0m);
        }

        private void ApplyBalancingDeltaCore(decimal clamped)
        {
            if (_balancingDelta != clamped)
            {
                _balancingDelta = clamped;
                OnPropertyChanged(nameof(BalancingDelta));
                OnPropertyChanged(nameof(BalancingDeltaText));
                OnPropertyChanged(nameof(BalancingDeltaDisplay));
                NotifyBalancingPresentationChanged();
                NotifyCalculatedFields();
            }
            else
            {
                NotifyBalancingPresentationChanged();
            }
        }

        public string BalancingDeltaText
        {
            get => _balancingDelta.ToString("0.##", CultureInfo.InvariantCulture);
            set
            {
                if (TryParseBalancingInput(value, out decimal parsed, out bool isEmptyOrZero))
                {
                    if (isEmptyOrZero) ResetBalancingToZero();
                    else SetBalancingDegrees(parsed);
                }
            }
        }

        public string BalancingCellEditText
        {
            get
            {
                if (HasAnyEmptyCriteria) return string.Empty;
                decimal val = _isPercentageBalancingMode ? EffectiveBalancingPercentage : _balancingDelta;
                return val.ToString("0.##", CultureInfo.InvariantCulture);
            }
            set
            {
                if (HasAnyEmptyCriteria) return;
                if (TryParseBalancingInput(value, out decimal parsed, out bool isEmptyOrZero))
                {
                    if (isEmptyOrZero)
                    {
                        ResetBalancingToZero();
                    }
                    else if (_isPercentageBalancingMode)
                    {
                        SetBalancingPercentage(parsed);
                    }
                    else
                    {
                        SetBalancingDegrees(parsed);
                    }
                }
                else
                {
                    OnPropertyChanged(nameof(BalancingCellEditText));
                }
            }
        }

        private static bool TryParseBalancingInput(string? rawInput, out decimal parsed, out bool isEmptyOrZero)
        {
            parsed = 0m;
            isEmptyOrZero = false;

            string clean = NormalizeAsciiDigits((rawInput ?? string.Empty).Trim())
                .Replace('٫', '.')
                .Replace(',', '.')
                .Replace('−', '-')
                .Replace('–', '-')
                .Replace("%", string.Empty)
                .Replace("٪", string.Empty)
                .Replace("درجات", string.Empty)
                .Replace("درجة", string.Empty)
                .Replace("درجه", string.Empty)
                .Replace("د", string.Empty)
                .Trim();

            if (clean.EndsWith("-") && !clean.StartsWith("-"))
            {
                clean = "-" + clean[..^1].Trim();
            }
            if (clean.EndsWith("+") && !clean.StartsWith("+"))
            {
                clean = clean[..^1].Trim();
            }
            if (clean.StartsWith("+"))
            {
                clean = clean[1..].Trim();
            }

            if (string.IsNullOrWhiteSpace(clean) || clean == "-")
            {
                isEmptyOrZero = true;
                return true;
            }

            if (decimal.TryParse(clean, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal val))
            {
                parsed = val;
                isEmptyOrZero = val == 0m;
                return true;
            }

            return false;
        }

        public string BalancingPrimaryText
        {
            get
            {
                if (HasAnyEmptyCriteria) return "—";
                if (_isPercentageBalancingMode)
                {
                    if (_balancingDelta == 0m) return "0%";
                    string sign = _balancingDelta > 0m ? "+" : "-";
                    string absPct = Math.Abs(EffectiveBalancingPercentage).ToString("0.##", CultureInfo.InvariantCulture);
                    return $"{sign}{absPct}%";
                }
                else
                {
                    if (_balancingDelta == 0m) return "0";
                    string sign = _balancingDelta > 0m ? "+" : "-";
                    string absDeg = Math.Abs(_balancingDelta).ToString("0.##", CultureInfo.InvariantCulture);
                    return $"{sign}{absDeg}";
                }
            }
        }

        public string BalancingSecondaryText
        {
            get
            {
                if (HasAnyEmptyCriteria || _balancingDelta == 0m)
                    return string.Empty;

                if (_isPercentageBalancingMode)
                {
                    string sign = _balancingDelta > 0m ? "+" : "-";
                    string absDeg = Math.Abs(_balancingDelta).ToString("0.##", CultureInfo.InvariantCulture);
                    return $" (\u200E{sign}{absDeg}\u200E\u200F د)";
                }

                return " د";
            }
        }

        public string BalancingDeltaForegroundHex
        {
            get
            {
                if (HasAnyEmptyCriteria) return "#94A3B8";
                if (_balancingDelta > 0m) return "#047857";
                if (_balancingDelta < 0m) return "#DC2626";
                return "#64748B";
            }
        }

        public string BalancingDeltaPillBgHex
        {
            get
            {
                if (HasAnyEmptyCriteria || _balancingDelta == 0m) return "Transparent";
                return _balancingDelta > 0m ? "#ECFDF5" : "#FEF2F2";
            }
        }

        public string BalancingDeltaPillBorderHex
        {
            get
            {
                if (HasAnyEmptyCriteria || _balancingDelta == 0m) return "Transparent";
                return _balancingDelta > 0m ? "#A7F3D0" : "#FECACA";
            }
        }

        public string BalancingCellTooltip
        {
            get
            {
                if (HasAnyEmptyCriteria)
                    return "لم تكتمل درجات تقييم هذا الموظف بعد";

                if (_balancingDelta == 0m)
                {
                    return _isPercentageBalancingMode
                        ? "لا توجد موازنة (0%) — انقر مرتين لإدخال النسبة المئوية يدوياً (مثلاً: -10 أو 5)"
                        : "لا توجد موازنة (0 درجة) — انقر مرتين لإدخال مقدار الدرجات يدوياً (مثلاً: -5 أو 5)";
                }

                string sign = _balancingDelta > 0m ? "+" : "-";
                string pctTxt = $"{sign}{Math.Abs(EffectiveBalancingPercentage).ToString("0.##", CultureInfo.InvariantCulture)}%";
                string degTxt = $"{sign}{Math.Abs(_balancingDelta).ToString("0.##", CultureInfo.InvariantCulture)}";
                return $"قبل الموازنة: {RawCriteriaSumOutOf100:0.##} / 100  |  الموازنة: \u200E{pctTxt}\u200E (\u200E{degTxt}\u200E درجة)  |  بعد الموازنة: {RawTotalOutOf100:0.##} / 100";
            }
        }

        private void NotifyBalancingPresentationChanged()
        {
            OnPropertyChanged(nameof(EffectiveBalancingPercentage));
            OnPropertyChanged(nameof(BalancingCellEditText));
            OnPropertyChanged(nameof(BalancingPrimaryText));
            OnPropertyChanged(nameof(BalancingSecondaryText));
            OnPropertyChanged(nameof(BalancingDeltaForegroundHex));
            OnPropertyChanged(nameof(BalancingDeltaPillBgHex));
            OnPropertyChanged(nameof(BalancingDeltaPillBorderHex));
            OnPropertyChanged(nameof(BalancingCellTooltip));
        }

        public string BalancingDeltaDisplay => _balancingDelta > 0m
            ? $"\u200E+{_balancingDelta.ToString("0.##", CultureInfo.InvariantCulture)}\u200E"
            : $"\u200E{_balancingDelta.ToString("0.##", CultureInfo.InvariantCulture)}\u200E";

        /// <summary>
        /// معادلة الخصم التدريجي المتساوي للغياب والتأخير:
        /// 0 -> 100% | أكبر من الحد المسموح -> 0% | بين 1 والحد المسموح -> تقسيم متساوٍ على (الحد المسموح + 1)
        /// </summary>
        public static decimal CalculateGradualScoreFromCount(int enteredCount, int maxAllowedCount)
        {
            if (enteredCount <= 0) return 100m;
            if (maxAllowedCount <= 0) return 0m;
            if (enteredCount > maxAllowedCount) return 0m;

            decimal steps = maxAllowedCount + 1m;
            decimal remainingSteps = steps - enteredCount;
            return Math.Round((remainingSteps / steps) * 100m, 2, MidpointRounding.AwayFromZero);
        }

        public void InitializeCriteria(
            IList<CriteriaColumnModel> criteriaColumns,
            Dictionary<int, decimal>? savedScoresByCriteriaId = null,
            decimal savedBalancingDelta = 0m,
            bool isCountBased = false,
            int maxAllowedCount = 3,
            Dictionary<int, int>? savedRawCountsByCriteriaId = null)
        {
            IsCountBasedMode = isCountBased;
            MaxAllowedCount = maxAllowedCount;
            DirectCalculatedScoreOverride = null;

            int count = criteriaColumns.Count;
            _scores = new int?[count];
            _maxScores = new int[count];
            _criteriaIds = new int[count];
            _balancingDelta = Math.Round(savedBalancingDelta, 2, MidpointRounding.AwayFromZero);
            _explicitPercentageValue = null;

            for (int i = 0; i < count; i++)
            {
                _criteriaIds[i] = criteriaColumns[i].CriteriaID;
                _maxScores[i] = isCountBased
                    ? 365
                    : (int)Math.Round(criteriaColumns[i].MaxScore, 0, MidpointRounding.AwayFromZero);

                if (isCountBased)
                {
                    if (savedRawCountsByCriteriaId != null && savedRawCountsByCriteriaId.TryGetValue(_criteriaIds[i], out int savedCnt))
                    {
                        _scores[i] = Math.Max(0, savedCnt);
                    }
                    else if (savedScoresByCriteriaId != null && savedScoresByCriteriaId.TryGetValue(_criteriaIds[i], out decimal savedScore))
                    {
                        // إذا كان مسجلاً من قبل بدرجة مئوية قديمة نحافظ على الدرجة المحفوظة حتى يعدل المستخدم العدد
                        DirectCalculatedScoreOverride = savedScore;
                        _scores[i] = 0;
                    }
                    else
                    {
                        _scores[i] = null;
                    }
                }
                else
                {
                    if (savedScoresByCriteriaId != null && savedScoresByCriteriaId.TryGetValue(_criteriaIds[i], out decimal val))
                    {
                        _scores[i] = (int)Math.Round(val, 0, MidpointRounding.AwayFromZero);
                    }
                    else
                    {
                        _scores[i] = null;
                    }
                }
            }

            OnPropertyChanged(nameof(BalancingDelta));
            OnPropertyChanged(nameof(BalancingDeltaText));
            OnPropertyChanged(nameof(BalancingDeltaDisplay));
            NotifyBalancingPresentationChanged();
            NotifyCalculatedFields();
        }

        public int CriteriaCount => _scores.Length;
        public int GetCriteriaIdAt(int index) => _criteriaIds[index];
        public int GetMaxScoreAt(int index) => _maxScores[index];
        public int GetScoreAt(int index) => (index >= 0 && index < _scores.Length) ? (_scores[index] ?? 0) : 0;
        public int? GetNullableScoreAt(int index) => (index >= 0 && index < _scores.Length) ? _scores[index] : null;

        public bool HasAnyEmptyCriteria =>
            _scores.Length > 0 && !DirectCalculatedScoreOverride.HasValue && _scores.Any(s => !s.HasValue);

        public bool IsCompletelyEmpty =>
            _scores.Length > 0 && !DirectCalculatedScoreOverride.HasValue && _scores.All(s => !s.HasValue);

        public int FirstEmptyCriteriaIndex
        {
            get
            {
                if (DirectCalculatedScoreOverride.HasValue) return -1;
                for (int i = 0; i < _scores.Length; i++)
                {
                    if (!_scores[i].HasValue) return i;
                }
                return -1;
            }
        }

        /// <summary>
        /// يُرجع الدرجة الفعلية من 100 التي تُحفظ في جدول الدرجات (أو null إذا كانت الخلية فارغة لم تُدخل بعد).
        /// </summary>
        public decimal? GetEffectiveCriteriaScoreForSave(int index)
        {
            if (index < 0 || index >= _scores.Length) return null;
            if (IsCountBasedMode)
            {
                if (DirectCalculatedScoreOverride.HasValue)
                    return DirectCalculatedScoreOverride.Value;
                if (!_scores[index].HasValue)
                    return null;
                return CalculateGradualScoreFromCount(_scores[index]!.Value, MaxAllowedCount);
            }
            return _scores[index].HasValue ? (decimal)_scores[index]!.Value : null;
        }

        public void SetScoreAt(int index, int? value)
        {
            if (index < 0 || index >= _scores.Length) return;

            DirectCalculatedScoreOverride = null;
            int? clamped;
            if (!value.HasValue)
            {
                clamped = null;
            }
            else
            {
                int maxAllowed = IsCountBasedMode ? 365 : _maxScores[index];
                clamped = value.Value < 0 ? 0 : (value.Value > maxAllowed ? maxAllowed : value.Value);
            }

            if (_scores[index] != clamped)
            {
                _scores[index] = clamped;
                OnPropertyChanged("Item[]");
                NotifyCalculatedFields();
            }
            else
            {
                NotifyCalculatedFields();
            }
        }

        [IndexerName("Item")]
        public string this[int index]
        {
            get
            {
                if (index < 0 || index >= _scores.Length) return string.Empty;
                return _scores[index].HasValue
                    ? _scores[index]!.Value.ToString(CultureInfo.InvariantCulture)
                    : string.Empty;
            }
            set
            {
                if (index < 0 || index >= _scores.Length) return;
                string clean = (value ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(clean))
                {
                    SetScoreAt(index, null);
                    return;
                }

                clean = NormalizeAsciiDigits(clean);

                if (int.TryParse(clean, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                {
                    if (!IsCountBasedMode)
                    {
                        int maxAllowed = _maxScores[index];
                        if (parsed > maxAllowed)
                        {
                            System.Windows.MessageBox.Show(
                                $"الدرجة المدخلة ({parsed}) للموظف ({EvaluationName}) تتجاوز الدرجة القصوى المسموحة لهذا المبدأ وهي ({maxAllowed}) درجة.\nسيتم ضبطها على الحد الأقصى المسموح ({maxAllowed}).",
                                "تنبيه تجاوز درجة المبدأ",
                                System.Windows.MessageBoxButton.OK,
                                System.Windows.MessageBoxImage.Warning);
                            parsed = maxAllowed;
                        }
                    }

                    if (parsed < 0) parsed = 0;
                    SetScoreAt(index, parsed);
                }
                else if (decimal.TryParse(clean.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal decVal))
                {
                    int rounded = (int)Math.Round(decVal, 0, MidpointRounding.AwayFromZero);
                    if (!IsCountBasedMode)
                    {
                        int maxAllowed = _maxScores[index];
                        if (rounded > maxAllowed) rounded = maxAllowed;
                    }
                    if (rounded < 0) rounded = 0;
                    SetScoreAt(index, rounded);
                }
            }
        }

        public static string NormalizeAsciiDigits(string input)
        {
            if (string.IsNullOrEmpty(input)) return string.Empty;
            char[] chars = input.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (chars[i] >= '\u0660' && chars[i] <= '\u0669')
                    chars[i] = (char)('0' + (chars[i] - '\u0660'));
                else if (chars[i] >= '\u06F0' && chars[i] <= '\u06F9')
                    chars[i] = (char)('0' + (chars[i] - '\u06F0'));
            }
            return new string(chars);
        }

        public void FillFullMarks()
        {
            DirectCalculatedScoreOverride = null;
            for (int i = 0; i < _scores.Length; i++)
            {
                // في وضع الغياب والتأخير: الدرجة الكاملة (100%) تعني أن عدد أيام الغياب/التأخير = 0
                _scores[i] = IsCountBasedMode ? 0 : _maxScores[i];
            }
            OnPropertyChanged("Item[]");
            NotifyCalculatedFields();
        }

        public void ClearMarksToZero()
        {
            DirectCalculatedScoreOverride = null;
            for (int i = 0; i < _scores.Length; i++)
            {
                // في وضع الغياب والتأخير: تصفير الدرجة (0%) يعني تجاوز الحد المسموح (MaxAllowedCount + 1)
                _scores[i] = IsCountBasedMode ? (MaxAllowedCount + 1) : 0;
            }
            OnPropertyChanged("Item[]");
            NotifyCalculatedFields();
        }

        public void ClearMarksToEmpty()
        {
            DirectCalculatedScoreOverride = null;
            for (int i = 0; i < _scores.Length; i++)
            {
                _scores[i] = null;
            }
            OnPropertyChanged("Item[]");
            NotifyCalculatedFields();
        }

        public decimal RawCriteriaSumOutOf100
        {
            get
            {
                if (IsCountBasedMode)
                {
                    if (DirectCalculatedScoreOverride.HasValue)
                        return DirectCalculatedScoreOverride.Value;
                    if (_scores.Length == 0 || !_scores[0].HasValue)
                        return 0m;
                    return CalculateGradualScoreFromCount(_scores[0]!.Value, MaxAllowedCount);
                }
                return _scores.Sum(s => s ?? 0);
            }
        }

        public decimal RawTotalOutOf100 => IsCompletelyEmpty
            ? 0m
            : Math.Clamp(
                Math.Round(RawCriteriaSumOutOf100 + _balancingDelta, 2, MidpointRounding.AwayFromZero),
                0m,
                100m);

        public decimal WeightedScore => IsCompletelyEmpty
            ? 0m
            : Math.Round((RawTotalOutOf100 / 100m) * EvaluatorWeight, 2, MidpointRounding.AwayFromZero);

        public string RawCriteriaSumDisplay => IsCompletelyEmpty ? "—" : (HasAnyEmptyCriteria ? $"{RawCriteriaSumOutOf100:0.##} (ناقص)" : $"{RawCriteriaSumOutOf100:0.##} / 100");
        public string RawTotalDisplay => IsCompletelyEmpty ? "—" : (HasAnyEmptyCriteria ? $"{RawTotalOutOf100:0.##} (ناقص)" : $"{RawTotalOutOf100:0.##} / 100");
        public string WeightedScoreDisplay => HasAnyEmptyCriteria ? "—" : $"{WeightedScore:0.##} من {EvaluatorWeight:0.##}";

        private void NotifyCalculatedFields()
        {
            OnPropertyChanged(nameof(HasAnyEmptyCriteria));
            OnPropertyChanged(nameof(IsCompletelyEmpty));
            OnPropertyChanged(nameof(RawCriteriaSumOutOf100));
            OnPropertyChanged(nameof(RawCriteriaSumDisplay));
            OnPropertyChanged(nameof(RawTotalOutOf100));
            OnPropertyChanged(nameof(WeightedScore));
            OnPropertyChanged(nameof(RawTotalDisplay));
            OnPropertyChanged(nameof(WeightedScoreDisplay));
            NotifyBalancingPresentationChanged();
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public class WeeklyEntrySheetModel
    {
        public int SheetID { get; set; }
        public string SheetName { get; set; } = string.Empty;
        public string TargetCategoryName { get; set; } = string.Empty;
        public int SortOrder { get; set; }
        public List<CriteriaColumnModel> CriteriaColumns { get; set; } = new();
        public ObservableCollection<WeeklyScoreRowViewModel> EmployeeRows { get; set; } = new();
    }

    public class WeeklyEvaluationWorkspaceModel
    {
        public int RecordID { get; set; }
        public int TemplateID { get; set; }
        public int TemplateVersionNumber { get; set; }
        public int EvaluatorID { get; set; }
        public string EvaluatorName { get; set; } = string.Empty;
        public string GroupName { get; set; } = string.Empty;
        public int EvalYear { get; set; }
        public int EvalMonth { get; set; }
        public DateTime? CreatedAt { get; set; }
        public string CreatedByUserName { get; set; } = string.Empty;
        public bool CanBeModified { get; set; } = true;
        public bool IsCountBasedEvaluation { get; set; }
        public string SystemGroupCode { get; set; } = string.Empty;
        public int MaxAllowedCount { get; set; } = 3;
        public bool IsMonthLocked { get; set; }
        public string LockedByUserName { get; set; } = string.Empty;
        public string UnmatchedEmployeesWarning { get; set; } = string.Empty;
        public List<WeeklyEntrySheetModel> Sheets { get; set; } = new();
    }

    public class EvaluationRecordSummaryDto
    {
        public int RecordID { get; set; }
        public int TemplateID { get; set; }
        public int VersionNumber { get; set; }
        public int EvaluatorID { get; set; }
        public string EvaluatorName { get; set; } = string.Empty;
        public string GroupName { get; set; } = string.Empty;
        public int EvalYear { get; set; }
        public int EvalMonth { get; set; }
        public int EvaluatedEmployeesCount { get; set; }
        public decimal TotalRawScoreSum { get; set; }
        public decimal AverageRawScore { get; set; }
        public DateTime CreatedAt { get; set; }
        public string CreatedByFullName { get; set; } = string.Empty;
        public DateTime? LastModifiedAt { get; set; }

        public string MonthArabicName => Services.IncentiveCalculatorService.GetArabicMonthName(EvalMonth);
        public string PeriodDisplay => $"شهر {MonthArabicName} {EvalYear} م";
        public string EvaluatorWithGroupDisplay => string.IsNullOrWhiteSpace(GroupName) ? EvaluatorName : $"{EvaluatorName} ({GroupName})";
        public string DropdownRecordDisplay => $"{EvaluatorWithGroupDisplay} — [{EvaluatedEmployeesCount} موظف | المتوسط: {AverageRawScore:0.##}%]";
        public string VersionDisplay => $"v{VersionNumber}";
        public string TotalScoreSumDisplay => EvaluatedEmployeesCount <= 0
            ? "0"
            : $"{TotalRawScoreSum:#,##0.##} / {(EvaluatedEmployeesCount * 100):#,##0}";
        public string AverageScoreDisplay => $"{AverageRawScore:0.##} %";
        public string CreatedAtDisplay => CreatedAt.ToString("yyyy-MM-dd hh:mm tt");
    }

    public class TemplateSyncEmployeeItem : INotifyPropertyChanged
    {
        private bool _isSelected;

        public Action? OnSelectionChanged { get; set; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    OnPropertyChanged();
                    OnSelectionChanged?.Invoke();
                }
            }
        }

        public int EmployeeID { get; set; }
        public string EvaluationName { get; set; } = string.Empty;
        public string SystemName { get; set; } = string.Empty;
        public string BranchName { get; set; } = string.Empty;
        public string CategoryName { get; set; } = string.Empty;
        public string FullJobDisplay { get; set; } = string.Empty;
        public string SheetName { get; set; } = string.Empty;
        public string SavedScoreDisplay { get; set; } = string.Empty;
        public bool IsNewSheetTarget { get; set; }

        public string SheetDisplay => IsNewSheetTarget ? $"{SheetName} (ورقة جديدة)" : SheetName;

        public WeeklyEntrySheetModel? MatchedSavedSheet { get; set; }
        public WeeklyEntrySheetModel? SourceLatestSheet { get; set; }
        public WeeklyScoreRowViewModel? SourceLatestEmployeeRow { get; set; }

        public WeeklyEntrySheetModel? ExistingSavedSheet { get; set; }
        public WeeklyScoreRowViewModel? ExistingSavedEmployeeRow { get; set; }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public class TemplateSyncComparisonResult
    {
        public List<TemplateSyncEmployeeItem> NewlyAddedToTemplate { get; set; } = new();
        public List<TemplateSyncEmployeeItem> RemovedFromTemplate { get; set; } = new();
        public bool HasAnyDifferences => NewlyAddedToTemplate.Count > 0 || RemovedFromTemplate.Count > 0;
    }
}











