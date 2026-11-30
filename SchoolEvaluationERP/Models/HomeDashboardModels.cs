using System;
using System.Collections.Generic;

namespace SchoolEvaluationERP.Models
{
    public enum EvaluatorCompletionKind
    {
        NotStarted = 0,
        Partial = 1,
        Completed = 2
    }

    public class DashboardNavigationRequest
    {
        public string TargetModuleCode { get; set; } = string.Empty;
        public int Year { get; set; }
        public int Month { get; set; }
        public int? EvaluatorId { get; set; }
        public int? TemplateId { get; set; }
        public int? RecordId { get; set; }
        public bool JumpToFirstMissingEmployee { get; set; }
        public bool OpenOnlyIncompleteFilter { get; set; }
        public int? MasterDataTabIndex { get; set; }
    }

    public class EvaluatorProgressRowDto
    {
        public int RowNumber { get; set; }
        public int EvaluatorID { get; set; }
        public int TemplateID { get; set; }
        public int? RecordID { get; set; }
        public string EvaluatorName { get; set; } = string.Empty;
        public string GroupName { get; set; } = string.Empty;
        public bool IsSystemGroup { get; set; }
        public bool IsMonthLocked { get; set; }

        public string AssignedUsersDisplay { get; set; } = string.Empty;
        public bool HasAssignedUsers { get; set; }

        public int TotalEmployeesCount { get; set; }
        public int EvaluatedEmployeesCount { get; set; }
        public int RemainingEmployeesCount => Math.Max(0, TotalEmployeesCount - EvaluatedEmployeesCount);

        public decimal CompletionPercent => TotalEmployeesCount <= 0
            ? 0m
            : Math.Round((decimal)EvaluatedEmployeesCount * 100m / TotalEmployeesCount, 1, MidpointRounding.AwayFromZero);

        public EvaluatorCompletionKind StatusKind { get; set; }

        public decimal? AverageRawScore { get; set; }

        public string EvaluatorWithGroupDisplay => string.IsNullOrWhiteSpace(GroupName) || GroupName == EvaluatorName
            ? EvaluatorName
            : $"{EvaluatorName} ({GroupName})";

        public string ProgressCountsDisplay => $"{EvaluatedEmployeesCount} / {TotalEmployeesCount}";
        public string CompletionPercentDisplay => $"{CompletionPercent:0.#}%";

        public string StatusBadgeText => StatusKind switch
        {
            EvaluatorCompletionKind.Completed => "✔ مكتمل بالكامل",
            EvaluatorCompletionKind.Partial => $"⏳ رصد جزئي (متبقي {RemainingEmployeesCount})",
            _ => $"🔴 لم يبدأ ({TotalEmployeesCount} موظف)"
        };

        public string StatusBgHex => StatusKind switch
        {
            EvaluatorCompletionKind.Completed => "#ECFDF5",
            EvaluatorCompletionKind.Partial => "#FFFBEB",
            _ => "#FEF2F2"
        };

        public string StatusBorderHex => StatusKind switch
        {
            EvaluatorCompletionKind.Completed => "#A7F3D0",
            EvaluatorCompletionKind.Partial => "#FDE68A",
            _ => "#FECACA"
        };

        public string StatusFgHex => StatusKind switch
        {
            EvaluatorCompletionKind.Completed => "#047857",
            EvaluatorCompletionKind.Partial => "#B45309",
            _ => "#B91C1C"
        };

        public string AverageScoreDisplay
        {
            get
            {
                if (!AverageRawScore.HasValue || EvaluatedEmployeesCount == 0)
                    return "—";
                return $"{AverageRawScore.Value:0.#}%{BalancingHintSuffix}";
            }
        }

        public string BalancingHintSuffix
        {
            get
            {
                if (IsSystemGroup || !AverageRawScore.HasValue || EvaluatedEmployeesCount < 3)
                    return string.Empty;
                if (AverageRawScore.Value >= 98.5m)
                    return " ⬆";
                if (AverageRawScore.Value < 75m)
                    return " ⬇";
                return string.Empty;
            }
        }

        public string AverageScoreFgHex
        {
            get
            {
                if (!AverageRawScore.HasValue || EvaluatedEmployeesCount == 0)
                    return "#64748B";
                if (!IsSystemGroup && EvaluatedEmployeesCount >= 3 && (AverageRawScore.Value >= 98.5m || AverageRawScore.Value < 75m))
                    return "#B45309";
                return "#1E40AF";
            }
        }

        public string PrimaryActionText => IsMonthLocked
            ? "👁 استعراض"
            : StatusKind switch
            {
                EvaluatorCompletionKind.Completed => "👁 استعراض",
                EvaluatorCompletionKind.Partial => "▶ إكمال الرصد",
                _ => "📝 بدء الرصد"
            };

        public bool CanOpenBalancing => !IsMonthLocked && RecordID.HasValue && RecordID.Value > 0 && EvaluatedEmployeesCount > 0;
    }

    public class DashboardAttentionAlertDto
    {
        public string Icon { get; set; } = "⚠";
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string ActionButtonText { get; set; } = "معالجة الآن ⬅";
        public string BgHex { get; set; } = "#FFFBEB";
        public string BorderHex { get; set; } = "#FCD34D";
        public string TitleFgHex { get; set; } = "#92400E";
        public string DescFgHex { get; set; } = "#B45309";
        public DashboardNavigationRequest NavigationTarget { get; set; } = new();
    }

    public class ComparisonMetricBarDto
    {
        public string Title { get; set; } = string.Empty;
        public string RightStatText { get; set; } = string.Empty;
        public string SubStatText { get; set; } = string.Empty;
        public double FillRatio { get; set; }
        public string BarHex { get; set; } = "#2563EB";
        public string BadgeBgHex { get; set; } = "#EFF6FF";
        public string BadgeFgHex { get; set; } = "#1E40AF";
    }

    public class PriorOpenMonthSuggestion
    {
        public int Year { get; set; }
        public int Month { get; set; }
        public string PeriodLabel { get; set; } = string.Empty;
        public int EnteredTemplatesCount { get; set; }
        public int TotalTemplatesCount { get; set; }
    }

    public class HomeDashboardSnapshot
    {
        public int Year { get; set; }
        public int Month { get; set; }
        public string PeriodLabel { get; set; } = string.Empty;
        public string PrevPeriodLabel { get; set; } = string.Empty;

        public bool IsAdminOrSupervisorView { get; set; }
        public bool CanViewFinancials { get; set; }
        public bool CanOpenBalancing { get; set; }
        public string CurrentUserFullName { get; set; } = string.Empty;
        public string CurrentUserRoleLabel { get; set; } = string.Empty;

        public bool IsMonthLocked { get; set; }
        public string LockedByUserName { get; set; } = string.Empty;
        public DateTime? LockedAt { get; set; }
        public string MonthStatusBadgeText { get; set; } = string.Empty;

        public PriorOpenMonthSuggestion? SuggestedPriorOpenMonth { get; set; }

        // تقدم إنجاز المقيمين
        public int TotalTemplatesCount { get; set; }
        public int CompletedTemplatesCount { get; set; }
        public int PartialTemplatesCount { get; set; }
        public int NotStartedTemplatesCount { get; set; }
        public int TotalEvaluatedSlots { get; set; }
        public int TotalRequiredSlots { get; set; }
        public decimal OverallEvaluatorCompletionPercent => TotalRequiredSlots <= 0
            ? 0m
            : Math.Round((decimal)TotalEvaluatedSlots * 100m / TotalRequiredSlots, 1, MidpointRounding.AwayFromZero);

        // المؤشرات التنفيذية والمالية ومقارنة الشهر السابق
        public int ContinuingEmployeesCount { get; set; }
        public int IncentiveEligibleEmployeesCount { get; set; }
        public int PrevContinuingEmployeesCount { get; set; }

        public decimal OverallAverageScore { get; set; }
        public decimal PrevOverallAverageScore { get; set; }
        public bool HasPrevMonthActivity { get; set; }

        public int DeservingEmployeesCount { get; set; }
        public decimal DeservingRatePercent { get; set; }
        public decimal PrevDeservingRatePercent { get; set; }

        public decimal ExpectedTotalPayout { get; set; }
        public decimal PrevExpectedTotalPayout { get; set; }

        public List<EvaluatorProgressRowDto> EvaluatorRows { get; set; } = new();
        public List<DashboardAttentionAlertDto> AttentionAlerts { get; set; } = new();
        public List<ComparisonMetricBarDto> BranchBars { get; set; } = new();
        public List<ComparisonMetricBarDto> CategoryHighlightBars { get; set; } = new();
    }
}
