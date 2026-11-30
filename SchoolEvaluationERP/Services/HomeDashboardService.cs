#nullable disable warnings
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.SqlClient;
using SchoolEvaluationERP.Models;

namespace SchoolEvaluationERP.Services
{
    public class HomeDashboardService
    {
        private readonly string _connectionString;

        public HomeDashboardService() : this(AppConfigService.ConnectionString) { }

        public HomeDashboardService(string connectionString)
        {
            _connectionString = connectionString;
        }

        private async Task<SqlConnection> OpenReadyConnectionAsync()
        {
            var conn = new SqlConnection(_connectionString);
            await DatabaseSchemaService.EnsureSchemaV2Async(conn);
            if (conn.State != ConnectionState.Open)
            {
                await conn.OpenAsync();
            }
            return conn;
        }

        private class ActiveEvalHeaderRow
        {
            public int EvaluatorID { get; set; }
            public int GroupID { get; set; }
            public string EvaluatorName { get; set; } = string.Empty;
            public string GroupName { get; set; } = string.Empty;
            public bool IsSystemGroup { get; set; }
        }

        private class SheetTargetRow
        {
            public int TemplateID { get; set; }
            public int SheetID { get; set; }
            public int TargetCategoryID { get; set; }
            public int? TargetBranchID { get; set; }
        }

        private class SavedRecordAggRow
        {
            public int RecordID { get; set; }
            public int TemplateID { get; set; }
            public int EvaluatorID { get; set; }
            public int SavedTotalEmployees { get; set; }
            public int CompletedEmployees { get; set; }
            public decimal? AverageCompletedScore { get; set; }
        }

        public async Task<HomeDashboardSnapshot> LoadDashboardSnapshotAsync(
            int year,
            int month,
            bool checkSmartPriorMonth = false)
        {
            var session = AuthService.CurrentSession;
            bool isAdmin = session?.IsAdmin == true;
            int currentUserId = session?.UserID ?? 0;

            bool canReadMaster = isAdmin || session?.HasPermission("MasterData", "read") == true;
            bool canReadIncentives = isAdmin || session?.HasPermission("IncentiveBasics", "read") == true;
            bool canReadTemplates = isAdmin || session?.HasPermission("Templates", "read") == true;
            bool canReadFinalReport = isAdmin || session?.HasPermission("FinalReport", "read") == true;
            bool canOpenBalancing = isAdmin || session?.HasPermission("ScoreBalancing", "read") == true;

            // المستخدم الذي لم يُمنح صلاحية (مدير النظام الشاملة - Admin) يُعامل دائماً كمستخدم عادي حتى لو مُنح جميع صلاحيات الشاشات
            bool isSupervisorView = isAdmin;
            bool canViewFinancials = isAdmin;

            DateTime prevDate = new DateTime(year, month, 1).AddMonths(-1);
            int prevYear = prevDate.Year;
            int prevMonth = prevDate.Month;

            string periodLabel = $"{IncentiveCalculatorService.GetArabicMonthName(month)} {year} م";
            string prevPeriodLabel = $"{IncentiveCalculatorService.GetArabicMonthName(prevMonth)} {prevYear} م";

            var snapshot = new HomeDashboardSnapshot
            {
                Year = year,
                Month = month,
                PeriodLabel = periodLabel,
                PrevPeriodLabel = prevPeriodLabel,
                IsAdminOrSupervisorView = isSupervisorView,
                CanViewFinancials = canViewFinancials,
                CanOpenBalancing = canOpenBalancing,
                CurrentUserFullName = session?.FullName ?? "مستخدم النظام",
                CurrentUserRoleLabel = isAdmin
                    ? "مدير النظام العام (لوحة المتابعة الشاملة)"
                    : "مستخدم عادي — لوحة مهام المقيم الشهرية"
            };

            using var conn = await OpenReadyConnectionAsync();
            var templateSvc = new TemplateService(_connectionString);
            await templateSvc.SyncAllSystemGroupTemplatesAsync(conn);
            await TemplateService.EnsureMonthlyTemplatesSeededAsync(conn);

            // 1. حالة إغلاق الشهر
            var (isLocked, lockedBy, lockedAt) = await MonthlyPeriodConfigService.GetMonthLockStatusAsync(conn, year, month);
            snapshot.IsMonthLocked = isLocked;
            snapshot.LockedByUserName = lockedBy;
            snapshot.LockedAt = lockedAt;
            snapshot.MonthStatusBadgeText = isLocked
                ? $"🔒 شهر ({periodLabel}) معتمد ومغلق نهائياً بواسطة ({(string.IsNullOrWhiteSpace(lockedBy) ? "مدير النظام" : lockedBy)})"
                : $"🔓 شهر ({periodLabel}) مفتوح للرصد والمراجعة";

            // 2. جلب المقيمين الفعالين والمستخدمين المسؤولين عن قوالبهم
            var allActiveEvaluators = (await conn.QueryAsync<ActiveEvalHeaderRow>(@"
                SELECT ev.EvaluatorID, ev.GroupID, ev.EvaluatorName,
                       ISNULL(eg.GroupName, N'') AS GroupName,
                       ISNULL(eg.IsSystemGroup, 0) AS IsSystemGroup
                FROM dbo.Evaluators ev
                INNER JOIN dbo.EvaluatorGroups eg ON ev.GroupID = eg.GroupID
                WHERE ev.IsActive = 1 AND eg.IsActive = 1
                ORDER BY ISNULL(eg.IsSystemGroup, 0) DESC, eg.GroupName ASC, ev.EvaluatorName ASC")).ToList();

            var assignedUsersRaw = (await conn.QueryAsync<dynamic>(@"
                SELECT tau.EvaluatorID, tau.UserID, u.FullName
                FROM dbo.TemplateAssignedUsers tau
                INNER JOIN dbo.Users u ON tau.UserID = u.UserID
                WHERE u.IsActive = 1
                ORDER BY u.FullName ASC")).ToList();

            var assignedUsersByEval = assignedUsersRaw
                .GroupBy(x => (int)x.EvaluatorID)
                .ToDictionary(
                    g => g.Key,
                    g => (
                        UserIds: g.Select(u => (int)u.UserID).ToHashSet(),
                        NamesDisplay: string.Join("، ", g.Select(u => (string)u.FullName))
                    ));

            // حل رقم القالب الفعلي لكل مقيم في الشهر المحدد باستعلام دفعي واحد عبر الشبكة
            var resolvedMap = await TemplateService.ResolveEffectiveTemplatesMapForMonthAsync(
                conn, year, month, allActiveEvaluators.Select(e => e.EvaluatorID));
            var resolvedTemplateByEval = resolvedMap
                .Where(kv => kv.Value.TemplateID > 0)
                .ToDictionary(kv => kv.Key, kv => kv.Value.TemplateID);

            // 3. الموظفون المستمرون الفعليون وإسناداتهم وأوزان الفئات للشهر المحدد
            var rawActiveEmps = (await conn.QueryAsync<dynamic>(@"
                SELECT EmployeeID, BranchID, CategoryID, HasIncentive, IsContinuing
                FROM dbo.Employees
                WHERE IsActive = 1")).ToList();

            var empSnaps = await MonthlyPeriodConfigService.GetEffectiveEmployeeSnapshotsAsync(conn, year, month);
            var continuingEmps = new List<(int EmployeeID, int BranchID, int CategoryID, bool HasIncentive)>();
            foreach (var re in rawActiveEmps)
            {
                int empId = (int)re.EmployeeID;
                int branchId = (int)re.BranchID;
                int catId = (int)re.CategoryID;
                bool hasInc = Convert.ToBoolean(re.HasIncentive);
                bool isCont = Convert.ToBoolean(re.IsContinuing);

                if (empSnaps.TryGetValue(empId, out var snap))
                {
                    catId = snap.CategoryID;
                    hasInc = snap.HasIncentive;
                    isCont = snap.IsContinuing;
                }

                if (isCont)
                {
                    continuingEmps.Add((empId, branchId, catId, hasInc));
                }
            }

            var contEmpById = continuingEmps.ToDictionary(e => e.EmployeeID);
            var effWeights = await MonthlyPeriodConfigService.GetEffectiveCategoryWeightsAsync(conn, year, month);
            var effAssignments = await MonthlyPeriodConfigService.GetEffectiveEmployeeAssignmentsAsync(conn, year, month);

            // المستبعدون يدوياً من القوالب
            var sysExcludedByGroup = (await conn.QueryAsync<dynamic>("SELECT GroupID, EmployeeID FROM dbo.SystemTemplateExcludedEmployees"))
                .GroupBy(x => (int)x.GroupID)
                .ToDictionary(g => g.Key, g => g.Select(x => (int)x.EmployeeID).ToHashSet());

            var resolvedTemplateIds = resolvedTemplateByEval.Values.Distinct().ToList();

            var tmplExcludedByTemplateId = resolvedTemplateIds.Count > 0
                ? (await conn.QueryAsync<dynamic>(
                    "SELECT TemplateID, EmployeeID FROM dbo.TemplateVersionExcludedEmployees WHERE TemplateID IN @TIDs",
                    new { TIDs = resolvedTemplateIds }))
                    .GroupBy(x => (int)x.TemplateID)
                    .ToDictionary(g => g.Key, g => g.Select(x => (int)x.EmployeeID).ToHashSet())
                : new Dictionary<int, HashSet<int>>();

            // أوراق وموظفو القوالب الفعالة لحساب إجمالي الموظفين المطلوبين بدقة في القوالب التي لم يُحفظ لها سجل بعد
            var sheetsByTemplate = new Dictionary<int, List<SheetTargetRow>>();
            var sheetSavedEmpsByTemplate = new Dictionary<int, HashSet<int>>();

            if (resolvedTemplateIds.Count > 0)
            {
                var sheetRows = (await conn.QueryAsync<SheetTargetRow>(@"
                    SELECT TemplateID, SheetID, TargetCategoryID, TargetBranchID
                    FROM dbo.TemplateSheets
                    WHERE TemplateID IN @TIDs", new { TIDs = resolvedTemplateIds })).ToList();

                sheetsByTemplate = sheetRows
                    .GroupBy(s => s.TemplateID)
                    .ToDictionary(g => g.Key, g => g.ToList());

                var seRows = (await conn.QueryAsync<dynamic>(@"
                    SELECT ts.TemplateID, se.EmployeeID
                    FROM dbo.SheetEmployees se
                    INNER JOIN dbo.TemplateSheets ts ON se.SheetID = ts.SheetID
                    WHERE ts.TemplateID IN @TIDs", new { TIDs = resolvedTemplateIds })).ToList();

                sheetSavedEmpsByTemplate = seRows
                    .GroupBy(x => (int)x.TemplateID)
                    .ToDictionary(g => g.Key, g => g.Select(x => (int)x.EmployeeID).ToHashSet());
            }

            // 4. السجلات المحفوظة فعلياً في الشهر المحدد (بما فيها الحفظ الجزئي NULL)
            var savedRecordAggs = (await conn.QueryAsync<SavedRecordAggRow>(@"
                SELECT er.RecordID,
                       er.TemplateID,
                       er.EvaluatorID,
                       ISNULL(Stats.TotalEmps, 0) AS SavedTotalEmployees,
                       ISNULL(Stats.CompletedEmps, 0) AS CompletedEmployees,
                       Stats.AvgScore AS AverageCompletedScore
                FROM dbo.EvaluationRecords er
                OUTER APPLY (
                    SELECT COUNT(1) AS TotalEmps,
                           SUM(CASE WHEN EmpAgg.IsCompleted = 1 THEN 1 ELSE 0 END) AS CompletedEmps,
                           AVG(CASE WHEN EmpAgg.IsCompleted = 1 THEN EmpAgg.TotalOut100 ELSE NULL END) AS AvgScore
                    FROM (
                        SELECT es.SheetID,
                               es.EmployeeID,
                               CASE WHEN COUNT(*) > 0 AND COUNT(*) = COUNT(es.GivenScore) THEN 1 ELSE 0 END AS IsCompleted,
                               CASE
                                   WHEN SUM(ISNULL(es.GivenScore, 0)) + ISNULL(MAX(adj.BalancingDelta), 0) > 100 THEN 100
                                   WHEN SUM(ISNULL(es.GivenScore, 0)) + ISNULL(MAX(adj.BalancingDelta), 0) < 0 THEN 0
                                   ELSE SUM(ISNULL(es.GivenScore, 0)) + ISNULL(MAX(adj.BalancingDelta), 0)
                               END AS TotalOut100
                        FROM dbo.EvaluationScores es
                        LEFT JOIN dbo.EvaluationEmployeeAdjustments adj
                            ON adj.RecordID = es.RecordID AND adj.SheetID = es.SheetID AND adj.EmployeeID = es.EmployeeID
                        WHERE es.RecordID = er.RecordID
                        GROUP BY es.SheetID, es.EmployeeID
                    ) EmpAgg
                ) Stats
                WHERE er.EvalYear = @Year AND er.EvalMonth = @Month
                ORDER BY er.RecordID DESC", new { Year = year, Month = month })).ToList();

            var savedRecByEval = savedRecordAggs
                .GroupBy(r => r.EvaluatorID)
                .ToDictionary(g => g.Key, g => g.First());

            var assignedEmpIdsByEval = effAssignments
                .GroupBy(a => a.EvaluatorID)
                .ToDictionary(g => g.Key, g => g.Select(x => x.EmployeeID).ToHashSet());

            var sysCategoriesByGroup = effWeights
                .Where(w => w.IsSystemGroup)
                .GroupBy(w => w.GroupID)
                .ToDictionary(g => g.Key, g => g.Select(x => x.CategoryID).ToHashSet());

            // 5. بناء صفوف متابعة إنجاز المقيمين
            var rawProgressRows = new List<EvaluatorProgressRowDto>();
            int evaluatorsWithoutTemplateCount = 0;

            foreach (var ev in allActiveEvaluators)
            {
                bool hasAssignedUser = assignedUsersByEval.TryGetValue(ev.EvaluatorID, out var uInfo) && uInfo.UserIds.Count > 0;
                bool isAssignedToCurrentUser = hasAssignedUser && uInfo.UserIds.Contains(currentUserId);

                if (!resolvedTemplateByEval.TryGetValue(ev.EvaluatorID, out int templateId) || templateId <= 0)
                {
                    // نحسب فقط المقيمين الذين لديهم موظفون مسندون فعلياً ولكن لم يُنشأ لهم قالب بعد
                    if (!ev.IsSystemGroup && assignedEmpIdsByEval.TryGetValue(ev.EvaluatorID, out var assignedSet) &&
                        assignedSet.Any(id => contEmpById.ContainsKey(id)))
                    {
                        evaluatorsWithoutTemplateCount++;
                    }
                    continue;
                }

                if (!isSupervisorView && !isAssignedToCurrentUser)
                    continue;

                int totalExpected;
                int evaluatedCount = 0;
                int? recordId = null;
                decimal? avgScore = null;

                if (savedRecByEval.TryGetValue(ev.EvaluatorID, out var savedAgg) && savedAgg.SavedTotalEmployees > 0)
                {
                    recordId = savedAgg.RecordID;
                    totalExpected = savedAgg.SavedTotalEmployees;
                    evaluatedCount = Math.Min(totalExpected, savedAgg.CompletedEmployees);
                    avgScore = savedAgg.AverageCompletedScore;
                }
                else
                {
                    if (ev.IsSystemGroup)
                    {
                        sysCategoriesByGroup.TryGetValue(ev.GroupID, out var sysCats);
                        sysCats ??= new HashSet<int>();
                        sysExcludedByGroup.TryGetValue(ev.GroupID, out var sysExcl);
                        sysExcl ??= new HashSet<int>();

                        totalExpected = continuingEmps.Count(e => sysCats.Contains(e.CategoryID) && !sysExcl.Contains(e.EmployeeID));
                    }
                    else
                    {
                        assignedEmpIdsByEval.TryGetValue(ev.EvaluatorID, out var assignedIds);
                        assignedIds ??= new HashSet<int>();
                        tmplExcludedByTemplateId.TryGetValue(templateId, out var exclIds);
                        exclIds ??= new HashSet<int>();
                        sheetsByTemplate.TryGetValue(templateId, out var tSheets);
                        tSheets ??= new List<SheetTargetRow>();
                        sheetSavedEmpsByTemplate.TryGetValue(templateId, out var sheetSavedIds);
                        sheetSavedIds ??= new HashSet<int>();

                        var eligibleSet = new HashSet<int>();
                        foreach (int empId in assignedIds)
                        {
                            if (exclIds.Contains(empId) || !contEmpById.TryGetValue(empId, out var empInfo))
                                continue;

                            bool coveredBySheet = sheetSavedIds.Contains(empId) || tSheets.Any(sh =>
                                sh.TargetCategoryID == empInfo.CategoryID &&
                                (!sh.TargetBranchID.HasValue || sh.TargetBranchID.Value <= 0 || sh.TargetBranchID.Value == empInfo.BranchID));

                            if (coveredBySheet || tSheets.Count == 0)
                            {
                                eligibleSet.Add(empId);
                            }
                        }
                        totalExpected = eligibleSet.Count;
                    }
                }

                if (totalExpected <= 0 && !recordId.HasValue)
                    continue;

                EvaluatorCompletionKind statusKind = evaluatedCount <= 0
                    ? EvaluatorCompletionKind.NotStarted
                    : (evaluatedCount >= totalExpected ? EvaluatorCompletionKind.Completed : EvaluatorCompletionKind.Partial);

                rawProgressRows.Add(new EvaluatorProgressRowDto
                {
                    EvaluatorID = ev.EvaluatorID,
                    TemplateID = templateId,
                    RecordID = recordId,
                    EvaluatorName = ev.EvaluatorName,
                    GroupName = ev.GroupName,
                    IsSystemGroup = ev.IsSystemGroup,
                    IsMonthLocked = isLocked,
                    HasAssignedUsers = hasAssignedUser,
                    AssignedUsersDisplay = hasAssignedUser ? uInfo.NamesDisplay : "غير مسند لمستخدم ⚠",
                    TotalEmployeesCount = totalExpected,
                    EvaluatedEmployeesCount = evaluatedCount,
                    StatusKind = statusKind,
                    AverageRawScore = avgScore
                });
            }

            // ترتيب ذكي: الرصد الجزئي أولاً، ثم من لم يبدأ بعد، ثم المكتملون
            var orderedProgress = rawProgressRows
                .OrderBy(r => r.StatusKind switch
                {
                    EvaluatorCompletionKind.Partial => 0,
                    EvaluatorCompletionKind.NotStarted => 1,
                    _ => 2
                })
                .ThenByDescending(r => r.IsSystemGroup)
                .ThenByDescending(r => r.RemainingEmployeesCount)
                .ThenBy(r => r.EvaluatorName)
                .ToList();

            for (int i = 0; i < orderedProgress.Count; i++)
            {
                orderedProgress[i].RowNumber = i + 1;
            }

            snapshot.EvaluatorRows = orderedProgress;
            snapshot.TotalTemplatesCount = orderedProgress.Count;
            snapshot.CompletedTemplatesCount = orderedProgress.Count(r => r.StatusKind == EvaluatorCompletionKind.Completed);
            snapshot.PartialTemplatesCount = orderedProgress.Count(r => r.StatusKind == EvaluatorCompletionKind.Partial);
            snapshot.NotStartedTemplatesCount = orderedProgress.Count(r => r.StatusKind == EvaluatorCompletionKind.NotStarted);
            snapshot.TotalEvaluatedSlots = orderedProgress.Sum(r => r.EvaluatedEmployeesCount);
            snapshot.TotalRequiredSlots = orderedProgress.Sum(r => r.TotalEmployeesCount);

            // 6. فحص ذكي للشهر السابق المفتوح (إذا كان الشهر الحالي فارغاً من الرصد والشهر السابق مفتوحاً وفيه رصد جارٍ)
            if (checkSmartPriorMonth && snapshot.TotalEvaluatedSlots == 0)
            {
                var (prevLocked, _, _) = await MonthlyPeriodConfigService.GetMonthLockStatusAsync(conn, prevYear, prevMonth);
                if (!prevLocked)
                {
                    int prevRecordsCount = await conn.ExecuteScalarAsync<int>(
                        "SELECT COUNT(1) FROM dbo.EvaluationRecords WHERE EvalYear = @Y AND EvalMonth = @M",
                        new { Y = prevYear, M = prevMonth });

                    if (prevRecordsCount > 0)
                    {
                        snapshot.SuggestedPriorOpenMonth = new PriorOpenMonthSuggestion
                        {
                            Year = prevYear,
                            Month = prevMonth,
                            PeriodLabel = prevPeriodLabel,
                            EnteredTemplatesCount = prevRecordsCount,
                            TotalTemplatesCount = Math.Max(prevRecordsCount, snapshot.TotalTemplatesCount)
                        };
                    }
                }
            }

            // إذا كان الحساب لمقيم عادي (غير مشرف)، نكتفي ببيانات قوالبه دون كشف التقارير المالية الشاملة للمدرسة
            if (!isSupervisorView)
            {
                snapshot.ContinuingEmployeesCount = snapshot.TotalRequiredSlots;
                return snapshot;
            }

            // 7. حساب الملخص التنفيذي والمالي ومقارنته بالشهر السابق + أشرطة الفروع والفئات
            var reportSvc = new FinalReportService(_connectionString);
            var currentReport = await reportSvc.GenerateMonthlyReportAsync(
                year,
                month,
                AppConfigService.DefaultDebitAccountName,
                AppConfigService.DefaultMaxIncentiveAmount,
                AppConfigService.DefaultMinIncentiveAmount,
                AppConfigService.RoundToNearest50);

            var prevReport = await reportSvc.GenerateMonthlyReportAsync(
                prevYear,
                prevMonth,
                AppConfigService.DefaultDebitAccountName,
                AppConfigService.DefaultMaxIncentiveAmount,
                AppConfigService.DefaultMinIncentiveAmount,
                AppConfigService.RoundToNearest50);

            int prevRecordsExist = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(1) FROM dbo.EvaluationRecords WHERE EvalYear = @Y AND EvalMonth = @M",
                new { Y = prevYear, M = prevMonth });

            snapshot.HasPrevMonthActivity = prevReport.IsMonthLocked || prevRecordsExist > 0;

            snapshot.ContinuingEmployeesCount = currentReport.TotalEmployeesCount;
            snapshot.IncentiveEligibleEmployeesCount = currentReport.Rows.Count(r => r.HasIncentive);
            snapshot.PrevContinuingEmployeesCount = prevReport.TotalEmployeesCount;

            snapshot.OverallAverageScore = currentReport.OverallAverageScore;
            snapshot.PrevOverallAverageScore = prevReport.OverallAverageScore;

            snapshot.DeservingEmployeesCount = currentReport.DeservingEmployeesCount;
            snapshot.DeservingRatePercent = snapshot.IncentiveEligibleEmployeesCount <= 0
                ? 0m
                : Math.Round((decimal)snapshot.DeservingEmployeesCount * 100m / snapshot.IncentiveEligibleEmployeesCount, 1, MidpointRounding.AwayFromZero);

            int prevEligible = prevReport.Rows.Count(r => r.HasIncentive);
            snapshot.PrevDeservingRatePercent = prevEligible <= 0
                ? 0m
                : Math.Round((decimal)prevReport.DeservingEmployeesCount * 100m / prevEligible, 1, MidpointRounding.AwayFromZero);

            snapshot.ExpectedTotalPayout = currentReport.TotalIncentivePayout;
            snapshot.PrevExpectedTotalPayout = prevReport.TotalIncentivePayout;

            // 8. مقارنة الفروع وأبرز الفئات
            var branchGroups = currentReport.Rows
                .GroupBy(r => string.IsNullOrWhiteSpace(r.BranchName) ? "غير محدد" : r.BranchName)
                .OrderByDescending(g => g.Count())
                .ToList();

            string[] branchPalette = { "#2563EB", "#059669", "#7C3AED", "#D97706" };
            int bIdx = 0;
            foreach (var bg in branchGroups)
            {
                decimal avg = bg.Any() ? Math.Round(bg.Average(x => x.MonthlyEvaluationAverage), 1, MidpointRounding.AwayFromZero) : 0m;
                int elig = bg.Count(x => x.HasIncentive);
                int des = bg.Count(x => x.HasIncentive && x.MonthlyEvaluationAverage >= 81m && (!currentReport.HasAnyCategoryIncentiveConfigured || x.FinalIncentiveAmount > 0m));
                decimal payout = bg.Sum(x => x.FinalIncentiveAmount);
                string hex = branchPalette[bIdx++ % branchPalette.Length];

                snapshot.BranchBars.Add(new ComparisonMetricBarDto
                {
                    Title = $"فرع {bg.Key} ({bg.Count()} موظف)",
                    RightStatText = $"متوسط الأداء: {avg:0.#}%",
                    SubStatText = canViewFinancials
                        ? $"المستحقون: {des} من {elig}  |  إجمالي الحافز: {payout:N0} ريال"
                        : $"المستحقون (≥ 81%): {des} من {elig} موظف",
                    FillRatio = Math.Clamp((double)(avg / 100m), 0.0, 1.0),
                    BarHex = hex,
                    BadgeBgHex = "#EFF6FF",
                    BadgeFgHex = "#1E40AF"
                });
            }

            var catStats = currentReport.Rows
                .GroupBy(r => string.IsNullOrWhiteSpace(r.CategoryName) ? "عام" : r.CategoryName)
                .Where(g => g.Count() > 0)
                .Select(g => new
                {
                    CatName = g.Key,
                    Count = g.Count(),
                    CompletedCount = g.Count(x => x.IsAllEvaluatorsCompleted),
                    Avg = Math.Round(g.Average(x => x.MonthlyEvaluationAverage), 1, MidpointRounding.AwayFromZero),
                    Payout = g.Sum(x => x.FinalIncentiveAmount)
                })
                .OrderByDescending(x => x.Avg)
                .ThenByDescending(x => x.Count)
                .ToList();

            int catRank = 1;
            foreach (var cs in catStats)
            {
                bool isHigh = cs.Avg >= 85m;
                bool isLow = cs.Avg < 75m;
                snapshot.CategoryHighlightBars.Add(new ComparisonMetricBarDto
                {
                    Title = $"{catRank++}. {cs.CatName} ({cs.Count} موظف)",
                    RightStatText = $"{cs.Avg:0.#}%",
                    SubStatText = canViewFinancials
                        ? $"مكتمل التقييم: {cs.CompletedCount}/{cs.Count}  |  الحافز: {cs.Payout:N0} ريال"
                        : $"مكتمل التقييم: {cs.CompletedCount} من {cs.Count} موظف",
                    FillRatio = Math.Clamp((double)(cs.Avg / 100m), 0.0, 1.0),
                    BarHex = isHigh ? "#10B981" : (isLow ? "#F59E0B" : "#3B82F6"),
                    BadgeBgHex = isHigh ? "#ECFDF5" : (isLow ? "#FFFBEB" : "#EFF6FF"),
                    BadgeFgHex = isHigh ? "#047857" : (isLow ? "#B45309" : "#1E40AF")
                });
            }

            // 9. بناء صندوق «تنبيهات تحتاج انتباهك» (عندما يكون الشهر مفتوحاً)
            if (!isLocked)
            {
                // تنبيه 1: فئات توزيع درجاتها != 100
                var activeCatNames = (await conn.QueryAsync<dynamic>("SELECT CategoryID, CategoryName FROM dbo.Categories WHERE IsActive = 1"))
                    .ToDictionary(x => (int)x.CategoryID, x => (string)x.CategoryName);

                var catsWithEmps = continuingEmps.Select(e => e.CategoryID).ToHashSet();
                var weightsByCat = effWeights.GroupBy(w => w.CategoryID).ToDictionary(g => g.Key, g => g.Sum(x => x.WeightScore));

                var invalidWeightCats = catsWithEmps
                    .Where(cid => activeCatNames.ContainsKey(cid) && (!weightsByCat.TryGetValue(cid, out decimal sumW) || sumW != 100m))
                    .Select(cid =>
                    {
                        weightsByCat.TryGetValue(cid, out decimal sw);
                        return $"{activeCatNames[cid]} ({sw:0}/100)";
                    })
                    .ToList();

                if (invalidWeightCats.Count > 0 && canReadMaster)
                {
                    snapshot.AttentionAlerts.Add(new DashboardAttentionAlertDto
                    {
                        Icon = "⚖",
                        Title = $"يوجد ({invalidWeightCats.Count}) فئة مجموع أوزان مقيميها لا يساوي 100 درجة",
                        Description = string.Join(" ، ", invalidWeightCats.Take(4)) + (invalidWeightCats.Count > 4 ? " ..." : ""),
                        ActionButtonText = "ضبط أوزان الفئات ⬅",
                        BgHex = "#FEF2F2",
                        BorderHex = "#FECACA",
                        TitleFgHex = "#991B1B",
                        DescFgHex = "#B91C1C",
                        NavigationTarget = new DashboardNavigationRequest
                        {
                            TargetModuleCode = "MasterData",
                            Year = year,
                            Month = month,
                            MasterDataTabIndex = 1
                        }
                    });
                }

                // تنبيه 2: فئات فيها موظفون مشمولون بالحافز وحدها الأعلى = 0 ريال
                var monthIncentives = (await conn.QueryAsync<dynamic>(@"
                    SELECT CategoryID, MaxIncentiveAmount
                    FROM dbo.MonthlyCategoryIncentives
                    WHERE EvalYear = @Y AND EvalMonth = @M",
                    new { Y = year, M = month }))
                    .ToDictionary(x => (int)x.CategoryID, x => (decimal)x.MaxIncentiveAmount);

                var eligibleCatIds = continuingEmps.Where(e => e.HasIncentive).Select(e => e.CategoryID).Distinct().ToList();
                var zeroIncentiveCats = eligibleCatIds
                    .Where(cid => activeCatNames.ContainsKey(cid) && (!monthIncentives.TryGetValue(cid, out decimal maxAmt) || maxAmt <= 0m))
                    .Select(cid => activeCatNames[cid])
                    .ToList();

                if (zeroIncentiveCats.Count > 0 && canReadIncentives)
                {
                    snapshot.AttentionAlerts.Add(new DashboardAttentionAlertDto
                    {
                        Icon = "💎",
                        Title = $"لم يُحدد مبلغ الحافز الأعلى لـ ({zeroIncentiveCats.Count}) فئة مشمولة بالحافز في هذا الشهر (0 ريال)",
                        Description = "الفئات: " + string.Join(" ، ", zeroIncentiveCats.Take(5)) + (zeroIncentiveCats.Count > 5 ? $" و({zeroIncentiveCats.Count - 5}) فئات أخرى" : ""),
                        ActionButtonText = "تحديد قيم الحوافز ⬅",
                        BgHex = "#FFFBEB",
                        BorderHex = "#FCD34D",
                        TitleFgHex = "#92400E",
                        DescFgHex = "#B45309",
                        NavigationTarget = new DashboardNavigationRequest
                        {
                            TargetModuleCode = "IncentiveBasics",
                            Year = year,
                            Month = month
                        }
                    });
                }

                // تنبيه 3: مقيمون فاعلون بدون قالب تقييم
                if (evaluatorsWithoutTemplateCount > 0 && canReadTemplates)
                {
                    snapshot.AttentionAlerts.Add(new DashboardAttentionAlertDto
                    {
                        Icon = "📝",
                        Title = $"يوجد ({evaluatorsWithoutTemplateCount}) مقيم مسند له موظفون وليس له قالب تقييم مُنشأ",
                        Description = "يرجى إنشاء قوالب التقييم لهؤلاء المقيمين حتى يتمكنوا من إدخال الدرجات الشهرية.",
                        ActionButtonText = "فتح قوالب التقييم ⬅",
                        BgHex = "#FEF2F2",
                        BorderHex = "#FECACA",
                        TitleFgHex = "#991B1B",
                        DescFgHex = "#B91C1C",
                        NavigationTarget = new DashboardNavigationRequest
                        {
                            TargetModuleCode = "Templates",
                            Year = year,
                            Month = month
                        }
                    });
                }

                // تنبيه 4: قوالب غير مسندة لمستخدم مسؤول
                var unassignedTemplates = orderedProgress.Where(r => !r.HasAssignedUsers).ToList();
                if (unassignedTemplates.Count > 0 && isAdmin && canReadTemplates)
                {
                    snapshot.AttentionAlerts.Add(new DashboardAttentionAlertDto
                    {
                        Icon = "👤",
                        Title = $"يوجد ({unassignedTemplates.Count}) قالب تقييم لم يُسند لمستخدم مسؤول",
                        Description = "القوالب: " + string.Join(" ، ", unassignedTemplates.Take(4).Select(x => x.EvaluatorName)) +
                                      (unassignedTemplates.Count > 4 ? $" و({unassignedTemplates.Count - 4}) قوالب أخرى" : ""),
                        ActionButtonText = "إسناد المستخدمين ⬅",
                        BgHex = "#EFF6FF",
                        BorderHex = "#93C5FD",
                        TitleFgHex = "#1E3A8A",
                        DescFgHex = "#1D4ED8",
                        NavigationTarget = new DashboardNavigationRequest
                        {
                            TargetModuleCode = "Templates",
                            Year = year,
                            Month = month,
                            EvaluatorId = unassignedTemplates[0].EvaluatorID
                        }
                    });
                }

                // تنبيه 5: موظفون ينقصهم إسناد مقيم في مجموعة مطلوبة لفئتهم
                var catReqGroupsMap = effWeights
                    .Where(w => !w.IsSystemGroup)
                    .GroupBy(w => w.CategoryID)
                    .ToDictionary(g => g.Key, g => g.Select(x => x.GroupID).ToList());

                var empGroupsAssigned = effAssignments
                    .GroupBy(a => a.EmployeeID)
                    .ToDictionary(g => g.Key, g => g.Select(x => x.GroupID).ToHashSet());

                int employeesMissingAssignmentCount = 0;
                foreach (var emp in continuingEmps)
                {
                    if (!catReqGroupsMap.TryGetValue(emp.CategoryID, out var reqGrps) || reqGrps.Count == 0)
                        continue;
                    empGroupsAssigned.TryGetValue(emp.EmployeeID, out var hasGrps);
                    if (reqGrps.Any(gid => hasGrps == null || !hasGrps.Contains(gid)))
                    {
                        employeesMissingAssignmentCount++;
                    }
                }

                if (employeesMissingAssignmentCount > 0 && canReadMaster)
                {
                    snapshot.AttentionAlerts.Add(new DashboardAttentionAlertDto
                    {
                        Icon = "👥",
                        Title = $"يوجد ({employeesMissingAssignmentCount}) موظف مستمر لم يُسند لمقيم في إحدى المجموعات المخصصة لفئته",
                        Description = "عدم إسناد المقيم للموظف يجعل تقييمه الشهري ناقصاً في التقرير النهائي.",
                        ActionButtonText = "مراجعة إسناد الموظفين ⬅",
                        BgHex = "#FFFBEB",
                        BorderHex = "#FCD34D",
                        TitleFgHex = "#92400E",
                        DescFgHex = "#B45309",
                        NavigationTarget = new DashboardNavigationRequest
                        {
                            TargetModuleCode = "MasterData",
                            Year = year,
                            Month = month,
                            MasterDataTabIndex = 2
                        }
                    });
                }

                // تنبيه 6: موظفون غير مكتملي التقييم في التقرير النهائي
                int incompleteEmployeesCount = currentReport.Rows.Count(r => !r.IsAllEvaluatorsCompleted);
                if (incompleteEmployeesCount > 0 && canReadFinalReport)
                {
                    snapshot.AttentionAlerts.Add(new DashboardAttentionAlertDto
                    {
                        Icon = "⏳",
                        Title = $"يوجد ({incompleteEmployeesCount}) موظف لم تكتمل تقييماتهم من جميع المقيمين في شهر ({periodLabel})",
                        Description = "اضغط لعرض قائمة الموظفين غير المكتملين ومعرفة اسم المقيم المتبقي أمام كل موظف قبل إغلاق الشهر.",
                        ActionButtonText = "عرض غير المكتملين ⬅",
                        BgHex = "#FFFBEB",
                        BorderHex = "#FCD34D",
                        TitleFgHex = "#92400E",
                        DescFgHex = "#B45309",
                        NavigationTarget = new DashboardNavigationRequest
                        {
                            TargetModuleCode = "FinalReport",
                            Year = year,
                            Month = month,
                            OpenOnlyIncompleteFilter = true
                        }
                    });
                }
            }

            return snapshot;
        }

        public static string BuildWhatsAppDelayedReminderText(HomeDashboardSnapshot snapshot)
        {
            var delayed = snapshot.EvaluatorRows
                .Where(r => r.StatusKind != EvaluatorCompletionKind.Completed)
                .ToList();

            if (delayed.Count == 0)
                return string.Empty;

            var sb = new StringBuilder();
            sb.AppendLine($"📌 *تذكير باستكمال رصد التقييم الشهري — شهر {snapshot.PeriodLabel}*");
            sb.AppendLine("الأخوة المسؤولون عن التقييم المحترمون، نأمل التكرم باستكمال رصد التقييمات المتبقية:");
            sb.AppendLine();

            int idx = 1;
            foreach (var row in delayed)
            {
                string resp = row.HasAssignedUsers ? $" [المسؤول: {row.AssignedUsersDisplay}]" : string.Empty;
                string state = row.StatusKind == EvaluatorCompletionKind.Partial
                    ? $"رصد جزئي — متبقي ({row.RemainingEmployeesCount}) من ({row.TotalEmployeesCount}) موظف"
                    : $"لم يبدأ الرصد بعد ({row.TotalEmployeesCount} موظف)";

                sb.AppendLine($"{idx++}. *{row.EvaluatorWithGroupDisplay}*{resp}: {state}");
            }

            sb.AppendLine();
            sb.Append("شاكرين تعاونكم لسرعة اعتماد وصرف حوافز الشهر في موعدها.");
            return sb.ToString();
        }
    }
}
