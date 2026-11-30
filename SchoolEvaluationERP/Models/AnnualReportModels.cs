using System;
using System.Collections.Generic;
using System.Linq;
using SchoolEvaluationERP.Services;

namespace SchoolEvaluationERP.Models
{
    public enum AnnualColumnMode
    {
        EvaluatorGroups = 0,
        IndividualEvaluators = 1
    }

    public class AnnualDynamicColumnDef
    {
        public string ColumnKey { get; set; } = string.Empty;
        public int EntityId { get; set; }
        public string HeaderTitle { get; set; } = string.Empty;
        public string SubHeaderTitle { get; set; } = string.Empty;
        public bool IsSystemGroup { get; set; }
        public int SortPriority { get; set; }
    }

    public class AnnualCellStat
    {
        public decimal AverageOut100 { get; set; }
        public int MonthsCount { get; set; }
        public string DisplayText => $"{AverageOut100:0.#}% ({MonthsCount} ش)";
    }

    public class AnnualPeriodMonthHeader
    {
        public int Year { get; set; }
        public int Month { get; set; }
        public int PeriodKey => (Year * 100) + Month;
        public bool IsLocked { get; set; }
        public string ShortTitle => $"{IncentiveCalculatorService.GetArabicMonthName(Month)} {Year}";
    }

    public class EmployeeMonthPointDto
    {
        public int Year { get; set; }
        public int Month { get; set; }
        public int PeriodKey => (Year * 100) + Month;
        public bool IsMonthLocked { get; set; }
        public decimal MonthlyWeightedAverage { get; set; }
        public decimal IncentiveAmount { get; set; }
        public string BreakdownSummary { get; set; } = string.Empty;

        public string MonthLabel => $"{IncentiveCalculatorService.GetArabicMonthName(Month)} {Year} م";
        public string MonthStatusText => IsMonthLocked ? "🔒 معتمد ومغلق" : "✔ مكتمل";
        public string MonthlyAverageDisplay => $"{MonthlyWeightedAverage:0.##}%";
        public string GradeText => AnnualEmployeeRowDto.GetGradeLabel(MonthlyWeightedAverage);
        public string IncentiveAmountDisplay => $"{IncentiveAmount:N0} ريال";
    }

    public class EmployeeEvaluatorAnnualStatDto
    {
        public int EvaluatorID { get; set; }
        public string EvaluatorName { get; set; } = string.Empty;
        public int GroupID { get; set; }
        public string GroupName { get; set; } = string.Empty;
        public bool IsSystemGroup { get; set; }
        public int MonthsCount { get; set; }
        public decimal AverageScoreOut100 { get; set; }

        public string MonthsDisplay => AnnualEmployeeRowDto.FormatArabicMonthsCount(MonthsCount);
        public string AverageDisplay => $"{AverageScoreOut100:0.#}%";
    }

    public class AnnualEmployeeRowDto
    {
        public int RowNumber { get; set; }
        public int EmployeeID { get; set; }
        public string SystemName { get; set; } = string.Empty;
        public string EvaluationName { get; set; } = string.Empty;
        public int BranchID { get; set; }
        public string BranchName { get; set; } = string.Empty;
        public int CategoryID { get; set; }
        public string CategoryName { get; set; } = string.Empty;
        public string JobTitle { get; set; } = string.Empty;
        public string JobTypeName { get; set; } = string.Empty;
        public bool HasIncentive { get; set; } = true;
        public bool IsContinuing { get; set; } = true;

        public string FullJobDisplay => string.IsNullOrWhiteSpace(JobTypeName)
            ? JobTitle
            : $"{JobTitle} ({JobTypeName})";

        public string ContinuingBadgeText => IsContinuing ? "مستمر ✔" : "منقطع";

        public int EvaluatedMonthsCount { get; set; }
        public string EvaluatedMonthsDisplay => FormatArabicMonthsCount(EvaluatedMonthsCount);
        public string EvaluatedMonthsTooltip { get; set; } = string.Empty;

        public decimal AnnualAverageScore { get; set; }
        public string AnnualAverageDisplay => $"{AnnualAverageScore:0.##}%";

        public decimal? TrendDelta { get; set; }

        public string TrendDisplay
        {
            get
            {
                if (!TrendDelta.HasValue)
                    return "—";
                decimal d = Math.Round(TrendDelta.Value, 1, MidpointRounding.AwayFromZero);
                if (d >= 1.5m)
                    return $"↗ +{d:0.#}%";
                if (d <= -1.5m)
                    return $"↘ {d:0.#}%";
                return "▬ مستقر";
            }
        }

        public string TrendTooltip
        {
            get
            {
                if (!TrendDelta.HasValue)
                    return "يتطلب شهرين مقيّمين على الأقل لحساب اتجاه التطور";
                decimal d = Math.Round(TrendDelta.Value, 1, MidpointRounding.AwayFromZero);
                if (d >= 1.5m)
                    return $"مستوى الموظف في تحسّن بمقدار (+{d:0.#}%) في النصف الأخير من الفترة مقارنة ببدايتها";
                if (d <= -1.5m)
                    return $"مستوى الموظف تراجع بمقدار ({d:0.#}%) في النصف الأخير من الفترة مقارنة ببدايتها — يحتاج متابعة";
                return "أداء الموظف متوازن ومستقر خلال الفترة";
            }
        }

        public string TrendBgHex
        {
            get
            {
                if (!TrendDelta.HasValue) return "#F8FAFC";
                if (TrendDelta.Value >= 1.5m) return "#ECFDF5";
                if (TrendDelta.Value <= -1.5m) return "#FEF2F2";
                return "#F1F5F9";
            }
        }

        public string TrendFgHex
        {
            get
            {
                if (!TrendDelta.HasValue) return "#94A3B8";
                if (TrendDelta.Value >= 1.5m) return "#047857";
                if (TrendDelta.Value <= -1.5m) return "#B91C1C";
                return "#475569";
            }
        }

        public string GradeText => GetGradeLabel(AnnualAverageScore);

        public string GradeBgHex => AnnualAverageScore switch
        {
            >= 90m => "#ECFDF5",
            >= 80m => "#EFF6FF",
            >= 60m => "#FFFBEB",
            _ => "#FEF2F2"
        };

        public string GradeFgHex => AnnualAverageScore switch
        {
            >= 90m => "#047857",
            >= 80m => "#1D4ED8",
            >= 60m => "#B45309",
            _ => "#B91C1C"
        };

        public decimal TotalAnnualIncentive { get; set; }
        public string TotalAnnualIncentiveDisplay => $"{TotalAnnualIncentive:N0}";

        public Dictionary<string, AnnualCellStat> GroupStatsByKey { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, AnnualCellStat> EvaluatorStatsByKey { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public List<EmployeeMonthPointDto> MonthlyTimeline { get; set; } = new();
        public List<EmployeeEvaluatorAnnualStatDto> EvaluatorSummaries { get; set; } = new();

        public string this[string colKey]
        {
            get
            {
                if (string.IsNullOrEmpty(colKey))
                    return "—";

                if (colKey.StartsWith("G_", StringComparison.OrdinalIgnoreCase))
                {
                    return GroupStatsByKey.TryGetValue(colKey, out var gs) ? gs.DisplayText : "—";
                }

                if (colKey.StartsWith("E_", StringComparison.OrdinalIgnoreCase))
                {
                    return EvaluatorStatsByKey.TryGetValue(colKey, out var es) ? es.DisplayText : "—";
                }

                return "—";
            }
        }

        public decimal? GetNumericColumnAverage(string colKey)
        {
            if (string.IsNullOrEmpty(colKey))
                return null;

            if (colKey.StartsWith("G_", StringComparison.OrdinalIgnoreCase))
                return GroupStatsByKey.TryGetValue(colKey, out var gs) ? gs.AverageOut100 : null;

            if (colKey.StartsWith("E_", StringComparison.OrdinalIgnoreCase))
                return EvaluatorStatsByKey.TryGetValue(colKey, out var es) ? es.AverageOut100 : null;

            return null;
        }

        public static string GetGradeLabel(decimal score) => score switch
        {
            >= 90m => "ممتاز",
            >= 80m => "جيد جداً",
            >= 60m => "مقبول",
            _ => "ضعيف"
        };

        public static string FormatArabicMonthsCount(int count) => count switch
        {
            0 => "0 شهر",
            1 => "شهر واحد",
            2 => "شهران",
            >= 3 and <= 10 => $"{count} أشهر",
            _ => $"{count} شهراً"
        };
    }

    public class AnnualPerformanceReportSummary
    {
        public int FromYear { get; set; }
        public int FromMonth { get; set; }
        public int ToYear { get; set; }
        public int ToMonth { get; set; }
        public bool OnlyClosedMonths { get; set; }
        public bool IncludeDiscontinued { get; set; }
        public AnnualColumnMode ColumnMode { get; set; } = AnnualColumnMode.EvaluatorGroups;

        public string PeriodRangeTitle =>
            $"من {Services.IncentiveCalculatorService.GetArabicMonthName(FromMonth)} {FromYear} م  إلى  {Services.IncentiveCalculatorService.GetArabicMonthName(ToMonth)} {ToYear} م";

        public List<AnnualPeriodMonthHeader> ActiveMonthsInPeriod { get; set; } = new();
        public List<AnnualDynamicColumnDef> AllGroupColumns { get; set; } = new();
        public List<AnnualDynamicColumnDef> AllEvaluatorColumns { get; set; } = new();
        public List<AnnualDynamicColumnDef> VisibleDynamicColumns { get; set; } = new();
        public List<AnnualEmployeeRowDto> Rows { get; set; } = new();

        public int TotalEvaluatedEmployees => Rows.Count;
        public decimal SchoolOverallAnnualAverage => Rows.Count == 0
            ? 0m
            : Math.Round(Rows.Average(r => r.AnnualAverageScore), 2, MidpointRounding.AwayFromZero);

        public int ExcellentCount => Rows.Count(r => r.AnnualAverageScore >= 90m);
        public int VeryGoodCount => Rows.Count(r => r.AnnualAverageScore >= 80m && r.AnnualAverageScore < 90m);
        public int AcceptableCount => Rows.Count(r => r.AnnualAverageScore >= 60m && r.AnnualAverageScore < 80m);
        public int WeakCount => Rows.Count(r => r.AnnualAverageScore < 60m);
        public decimal TotalAnnualIncentivesPayout => Rows.Count == 0 ? 0m : Rows.Sum(r => r.TotalAnnualIncentive);
    }
}
