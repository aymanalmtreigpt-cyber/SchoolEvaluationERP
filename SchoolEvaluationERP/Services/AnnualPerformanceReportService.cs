using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ClosedXML.Excel;
using Dapper;
using Microsoft.Data.SqlClient;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolEvaluationERP.Models;

namespace SchoolEvaluationERP.Services
{
    public class AnnualPerformanceReportService
    {
        private readonly string _connectionString;

        public AnnualPerformanceReportService() : this(AppConfigService.ConnectionString) { }

        public AnnualPerformanceReportService(string connectionString)
        {
            _connectionString = connectionString;
        }

        private class RawPeriodEvaluatorScoreRow
        {
            public int EvalYear { get; set; }
            public int EvalMonth { get; set; }
            public int EmployeeID { get; set; }
            public int EvaluatorID { get; set; }
            public int GroupID { get; set; }
            public string GroupName { get; set; } = string.Empty;
            public bool IsSystemGroup { get; set; }
            public string EvaluatorName { get; set; } = string.Empty;
            public decimal RawMonthSumOutOf100 { get; set; }
            public string SnapshotEvaluationName { get; set; } = string.Empty;
            public string SnapshotSystemName { get; set; } = string.Empty;
            public string SnapshotBranchName { get; set; } = string.Empty;
            public string SnapshotCategoryName { get; set; } = string.Empty;
            public string SnapshotJobTitle { get; set; } = string.Empty;
            public string SnapshotJobTypeName { get; set; } = string.Empty;
            public bool SnapshotHasIncentive { get; set; }
        }

        private class ClosedMonthRow
        {
            public int EvalYear { get; set; }
            public int EvalMonth { get; set; }
            public bool IsLocked { get; set; }
            public string? SnapshotJson { get; set; }
        }

        private class LiveEmployeeMeta
        {
            public int EmployeeID { get; set; }
            public string SystemName { get; set; } = string.Empty;
            public string EvaluationName { get; set; } = string.Empty;
            public int BranchID { get; set; }
            public string BranchName { get; set; } = string.Empty;
            public int CategoryID { get; set; }
            public string CategoryName { get; set; } = string.Empty;
            public string JobTitle { get; set; } = string.Empty;
            public string JobTypeName { get; set; } = string.Empty;
            public bool HasIncentive { get; set; }
            public bool IsContinuing { get; set; }
            public bool IsActive { get; set; }
        }

        private static string NormalizeArabicSearch(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            return text.Trim()
                .Replace('أ', 'ا')
                .Replace('إ', 'ا')
                .Replace('آ', 'ا')
                .Replace('ة', 'ه')
                .Replace('ى', 'ي')
                .Replace("ـ", string.Empty);
        }

        public async Task<List<int>> GetAvailableReportYearsAsync()
        {
            int currentYear = DateTime.Now.Year;
            var yearSet = new HashSet<int>
            {
                currentYear - 2,
                currentYear - 1,
                currentYear,
                currentYear + 1,
                currentYear + 2
            };

            try
            {
                using var conn = new SqlConnection(_connectionString);
                await DatabaseSchemaService.EnsureSchemaV2Async(conn);
                if (conn.State != ConnectionState.Open)
                    await conn.OpenAsync();

                var dbYears = await conn.QueryAsync<int>(@"
                    SELECT DISTINCT EvalYear
                    FROM (
                        SELECT EvalYear FROM dbo.EvaluationRecords WHERE EvalYear BETWEEN 2000 AND 2100
                        UNION
                        SELECT EvalYear FROM dbo.MonthlyClosedReports WHERE EvalYear BETWEEN 2000 AND 2100
                        UNION
                        SELECT EvalYear FROM dbo.MonthlyEmployeeSnapshots WHERE EvalYear BETWEEN 2000 AND 2100
                        UNION
                        SELECT EvalYear FROM dbo.MonthlyCategoryEvaluatorGroups WHERE EvalYear BETWEEN 2000 AND 2100
                    ) AS HistoricalYears");

                foreach (int y in dbYears)
                {
                    yearSet.Add(y);
                }

                int minYear = yearSet.Min();
                int maxYear = yearSet.Max();
                for (int y = minYear; y <= maxYear; y++)
                {
                    yearSet.Add(y);
                }
            }
            catch
            {
                // في حال تعذر الاستعلام الأولي يُكتفى بالنطاق الافتراضي حول السنة الحالية
            }

            var sortedYears = yearSet.ToList();
            sortedYears.Sort();
            return sortedYears;
        }

        public async Task<AnnualPerformanceReportSummary> LoadFullPeriodSummaryAsync(
            int fromYear,
            int fromMonth,
            int toYear,
            int toMonth,
            bool onlyClosedMonths,
            bool roundToNearest50)
        {
            int startKey = (fromYear * 100) + fromMonth;
            int endKey = (toYear * 100) + toMonth;
            if (startKey > endKey)
            {
                (fromYear, toYear) = (toYear, fromYear);
                (fromMonth, toMonth) = (toMonth, fromMonth);
                (startKey, endKey) = (endKey, startKey);
            }

            var summary = new AnnualPerformanceReportSummary
            {
                FromYear = fromYear,
                FromMonth = fromMonth,
                ToYear = toYear,
                ToMonth = toMonth,
                OnlyClosedMonths = onlyClosedMonths
            };

            using var conn = new SqlConnection(_connectionString);
            await DatabaseSchemaService.EnsureSchemaV2Async(conn);
            if (conn.State != ConnectionState.Open)
                await conn.OpenAsync();

            // 1. جلب بيانات جميع الموظفين في النظام (المستمرين والمنقطعين) لربط الفروع والفئات الحالية بدقة
            var liveEmployees = (await conn.QueryAsync<LiveEmployeeMeta>(@"
                SELECT e.EmployeeID, e.SystemName, e.EvaluationName,
                       e.BranchID, ISNULL(b.BranchName, N'') AS BranchName,
                       e.CategoryID, ISNULL(c.CategoryName, N'') AS CategoryName,
                       ISNULL(j.JobTitle, N'') AS JobTitle,
                       ISNULL(jt.JobTypeName, N'') AS JobTypeName,
                       e.HasIncentive, e.IsContinuing, e.IsActive
                FROM dbo.Employees e
                LEFT JOIN dbo.Branches b ON e.BranchID = b.BranchID
                LEFT JOIN dbo.Categories c ON e.CategoryID = c.CategoryID
                LEFT JOIN dbo.Jobs j ON e.JobID = j.JobID
                LEFT JOIN dbo.JobTypes jt ON e.JobTypeID = jt.JobTypeID")).ToDictionary(x => x.EmployeeID);

            var branchIdByName = liveEmployees.Values
                .Where(x => x.BranchID > 0 && !string.IsNullOrWhiteSpace(x.BranchName))
                .GroupBy(x => x.BranchName.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().BranchID, StringComparer.OrdinalIgnoreCase);

            var catIdByName = liveEmployees.Values
                .Where(x => x.CategoryID > 0 && !string.IsNullOrWhiteSpace(x.CategoryName))
                .GroupBy(x => x.CategoryName.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().CategoryID, StringComparer.OrdinalIgnoreCase);

            // 2. جلب التقارير الشهرية المعتمدة والمغلقة في الفترة دفعة واحدة
            var closedRows = (await conn.QueryAsync<ClosedMonthRow>(@"
                SELECT EvalYear, EvalMonth, IsLocked, SnapshotJson
                FROM dbo.MonthlyClosedReports
                WHERE IsLocked = 1
                  AND (EvalYear * 100 + EvalMonth) BETWEEN @StartKey AND @EndKey",
                new { StartKey = startKey, EndKey = endKey })).ToList();

            var closedSummaryByPeriod = new Dictionary<int, MonthlyFinalReportSummary>();
            foreach (var cr in closedRows)
            {
                if (string.IsNullOrWhiteSpace(cr.SnapshotJson)) continue;
                try
                {
                    var parsed = JsonSerializer.Deserialize<MonthlyFinalReportSummary>(cr.SnapshotJson);
                    if (parsed != null)
                    {
                        closedSummaryByPeriod[(cr.EvalYear * 100) + cr.EvalMonth] = parsed;
                    }
                }
                catch { }
            }

            // 3. جلب كافة درجات المقيمين المكتملة لجميع أشهر الفترة في استعلام واحد سريع عبر الشبكة
            var rawEvalScores = (await conn.QueryAsync<RawPeriodEvaluatorScoreRow>(@"
                SELECT er.EvalYear,
                       er.EvalMonth,
                       es.EmployeeID,
                       er.EvaluatorID,
                       ev.GroupID,
                       ISNULL(eg.GroupName, N'مجموعة عامة') AS GroupName,
                       ISNULL(eg.IsSystemGroup, 0) AS IsSystemGroup,
                       ev.EvaluatorName,
                       CASE
                           WHEN SUM(es.GivenScore) + ISNULL(MAX(adj.BalancingDelta), 0) > 100 THEN 100
                           WHEN SUM(es.GivenScore) + ISNULL(MAX(adj.BalancingDelta), 0) < 0 THEN 0
                           ELSE SUM(es.GivenScore) + ISNULL(MAX(adj.BalancingDelta), 0)
                       END AS RawMonthSumOutOf100,
                       ISNULL(MAX(es.SnapshotEvaluationName), N'') AS SnapshotEvaluationName,
                       ISNULL(MAX(es.SnapshotSystemName), N'') AS SnapshotSystemName,
                       ISNULL(MAX(es.SnapshotBranchName), N'') AS SnapshotBranchName,
                       ISNULL(MAX(es.SnapshotCategoryName), N'') AS SnapshotCategoryName,
                       ISNULL(MAX(es.SnapshotJobTitle), N'') AS SnapshotJobTitle,
                       ISNULL(MAX(es.SnapshotJobTypeName), N'') AS SnapshotJobTypeName,
                       CAST(ISNULL(MAX(CAST(es.SnapshotHasIncentive AS INT)), 1) AS BIT) AS SnapshotHasIncentive
                FROM dbo.EvaluationScores es
                INNER JOIN dbo.EvaluationRecords er ON es.RecordID = er.RecordID
                INNER JOIN dbo.Evaluators ev ON er.EvaluatorID = ev.EvaluatorID
                LEFT JOIN dbo.EvaluatorGroups eg ON ev.GroupID = eg.GroupID
                LEFT JOIN dbo.EvaluationEmployeeAdjustments adj
                    ON adj.RecordID = es.RecordID AND adj.SheetID = es.SheetID AND adj.EmployeeID = es.EmployeeID
                WHERE (er.EvalYear * 100 + er.EvalMonth) BETWEEN @StartKey AND @EndKey
                GROUP BY er.EvalYear, er.EvalMonth, es.EmployeeID, er.EvaluatorID, ev.GroupID, eg.GroupName, eg.IsSystemGroup, ev.EvaluatorName, es.SheetID
                HAVING COUNT(*) > 0 AND COUNT(*) = COUNT(es.GivenScore)",
                new { StartKey = startKey, EndKey = endKey })).ToList();

            // توحيد قراءة كل مقيم لكل موظف في الشهر الواحد (في حال تكرر في أكثر من ورقة)
            var dedupScoresByPeriodAndEmp = rawEvalScores
                .GroupBy(x => (PeriodKey: (x.EvalYear * 100) + x.EvalMonth, x.EmployeeID))
                .ToDictionary(
                    g => g.Key,
                    g => g.GroupBy(s => s.EvaluatorID)
                          .Select(eg =>
                          {
                              var first = eg.First();
                              return new RawPeriodEvaluatorScoreRow
                              {
                                  EvalYear = first.EvalYear,
                                  EvalMonth = first.EvalMonth,
                                  EmployeeID = first.EmployeeID,
                                  EvaluatorID = first.EvaluatorID,
                                  GroupID = first.GroupID,
                                  GroupName = first.GroupName,
                                  IsSystemGroup = first.IsSystemGroup,
                                  EvaluatorName = first.EvaluatorName,
                                  RawMonthSumOutOf100 = Math.Min(100m, eg.Average(z => z.RawMonthSumOutOf100)),
                                  SnapshotEvaluationName = first.SnapshotEvaluationName,
                                  SnapshotSystemName = first.SnapshotSystemName,
                                  SnapshotBranchName = first.SnapshotBranchName,
                                  SnapshotCategoryName = first.SnapshotCategoryName,
                                  SnapshotJobTitle = first.SnapshotJobTitle,
                                  SnapshotJobTypeName = first.SnapshotJobTypeName,
                                  SnapshotHasIncentive = first.SnapshotHasIncentive
                              };
                          }).ToList());

            // تحديد الأشهر التي فيها نشاط فعلي (إما مغلقة أو فيها تقييمات مدخلة) لتجنب حساب أشهر مستقبلية فارغة
            var activePeriodKeys = closedSummaryByPeriod.Keys
                .Concat(rawEvalScores.Select(x => (x.EvalYear * 100) + x.EvalMonth))
                .Distinct()
                .OrderBy(k => k)
                .ToList();

            var monthlyReportService = new FinalReportService(_connectionString);
            var includedMonthRowsByEmp = new Dictionary<int, List<EmployeeMonthPointDto>>();
            var fallbackMetaByEmp = new Dictionary<int, LiveEmployeeMeta>();
            var activeMonthsList = new List<AnnualPeriodMonthHeader>();

            foreach (int pKey in activePeriodKeys)
            {
                int y = pKey / 100;
                int m = pKey % 100;
                bool isLocked = closedSummaryByPeriod.TryGetValue(pKey, out var monthReport);

                if (onlyClosedMonths && !isLocked)
                    continue;

                if (!isLocked)
                {
                    monthReport = await monthlyReportService.GenerateMonthlyReportAsync(
                        y,
                        m,
                        AppConfigService.DefaultDebitAccountName,
                        AppConfigService.DefaultMaxIncentiveAmount,
                        AppConfigService.DefaultMinIncentiveAmount,
                        roundToNearest50,
                        ignoreLockedSnapshot: false);
                }

                if (monthReport == null || monthReport.Rows.Count == 0)
                    continue;

                bool anyEmpIncludedInThisMonth = false;

                foreach (var mRow in monthReport.Rows)
                {
                    bool hasAnyEvaluatorScoreInMonth = dedupScoresByPeriodAndEmp.ContainsKey((pKey, mRow.EmployeeID));

                    // حماية المتوسط السنوي:
                    // - في الشهر المغلق المعتمد: يدخل الموظف إذا كان قد قُيّم فعلياً أو اكتمل تقييمه في ذلك الشهر المعتمد.
                    // - في الشهر المفتوح: لا يدخل الشهر إلا إذا اكتمل تقييم الموظف من جميع مقيميه حتى لا يخسف الشهر الجاري الناقص متوسطه السنوي.
                    bool includeForEmployee = isLocked
                        ? (hasAnyEvaluatorScoreInMonth || mRow.IsAllEvaluatorsCompleted || mRow.MonthlyEvaluationAverage > 0m)
                        : mRow.IsAllEvaluatorsCompleted;

                    if (!includeForEmployee)
                        continue;

                    anyEmpIncludedInThisMonth = true;

                    if (!includedMonthRowsByEmp.TryGetValue(mRow.EmployeeID, out var timeline))
                    {
                        timeline = new List<EmployeeMonthPointDto>();
                        includedMonthRowsByEmp[mRow.EmployeeID] = timeline;
                    }

                    timeline.Add(new EmployeeMonthPointDto
                    {
                        Year = y,
                        Month = m,
                        IsMonthLocked = isLocked,
                        MonthlyWeightedAverage = mRow.MonthlyEvaluationAverage,
                        IncentiveAmount = mRow.FinalIncentiveAmount,
                        BreakdownSummary = mRow.EvaluatorsBreakdownSummary
                    });

                    if (!liveEmployees.ContainsKey(mRow.EmployeeID) && !fallbackMetaByEmp.ContainsKey(mRow.EmployeeID))
                    {
                        fallbackMetaByEmp[mRow.EmployeeID] = new LiveEmployeeMeta
                        {
                            EmployeeID = mRow.EmployeeID,
                            SystemName = mRow.SystemName,
                            EvaluationName = mRow.EvaluationName,
                            BranchID = mRow.BranchID,
                            BranchName = mRow.BranchName,
                            CategoryID = mRow.CategoryID,
                            CategoryName = mRow.CategoryName,
                            JobTitle = mRow.JobTitle,
                            JobTypeName = mRow.JobTypeName,
                            HasIncentive = mRow.HasIncentive,
                            IsContinuing = false,
                            IsActive = false
                        };
                    }
                }

                if (anyEmpIncludedInThisMonth)
                {
                    activeMonthsList.Add(new AnnualPeriodMonthHeader
                    {
                        Year = y,
                        Month = m,
                        IsLocked = isLocked
                    });
                }
            }

            summary.ActiveMonthsInPeriod = activeMonthsList;

            // فهارس تعريف الأعمدة الديناميكية للمجموعات والمقيمين الأفراد
            var groupDefsByKey = new Dictionary<string, AnnualDynamicColumnDef>(StringComparer.OrdinalIgnoreCase);
            var evalDefsByKey = new Dictionary<string, AnnualDynamicColumnDef>(StringComparer.OrdinalIgnoreCase);

            var allEmployeeRows = new List<AnnualEmployeeRowDto>();

            foreach (var kvp in includedMonthRowsByEmp)
            {
                int empId = kvp.Key;
                var timeline = kvp.Value.OrderBy(t => t.PeriodKey).ToList();
                if (timeline.Count == 0) continue;

                LiveEmployeeMeta? meta = liveEmployees.TryGetValue(empId, out var liveMeta)
                    ? liveMeta
                    : (fallbackMetaByEmp.TryGetValue(empId, out var fbMeta) ? fbMeta : null);

                if (meta == null)
                {
                    var sampleRaw = rawEvalScores.FirstOrDefault(r => r.EmployeeID == empId);
                    if (sampleRaw == null) continue;

                    branchIdByName.TryGetValue(sampleRaw.SnapshotBranchName.Trim(), out int bId);
                    catIdByName.TryGetValue(sampleRaw.SnapshotCategoryName.Trim(), out int cId);

                    meta = new LiveEmployeeMeta
                    {
                        EmployeeID = empId,
                        EvaluationName = sampleRaw.SnapshotEvaluationName,
                        SystemName = sampleRaw.SnapshotSystemName,
                        BranchID = bId,
                        BranchName = sampleRaw.SnapshotBranchName,
                        CategoryID = cId,
                        CategoryName = sampleRaw.SnapshotCategoryName,
                        JobTitle = sampleRaw.SnapshotJobTitle,
                        JobTypeName = sampleRaw.SnapshotJobTypeName,
                        HasIncentive = sampleRaw.SnapshotHasIncentive,
                        IsContinuing = false,
                        IsActive = false
                    };
                }

                bool effectiveIsContinuing = meta.IsActive && meta.IsContinuing;

                // تجميع درجات المقيمين والمجموعات حصرياً للأشهر المحتسبة لهذا الموظف
                var includedPeriodSet = timeline.Select(t => t.PeriodKey).ToHashSet();
                var evalScoresAcrossMonths = new Dictionary<int, (string EvalName, int GroupId, string GroupName, bool IsSys, List<decimal> Scores)>();
                var groupMonthlyScores = new Dictionary<int, (string GroupName, bool IsSys, List<decimal> MonthAvgs)>();

                foreach (int pKey in includedPeriodSet)
                {
                    if (!dedupScoresByPeriodAndEmp.TryGetValue((pKey, empId), out var monthEvalScores) || monthEvalScores.Count == 0)
                        continue;

                    foreach (var es in monthEvalScores)
                    {
                        if (!evalScoresAcrossMonths.TryGetValue(es.EvaluatorID, out var evalBucket))
                        {
                            evalBucket = (es.EvaluatorName, es.GroupID, es.GroupName, es.IsSystemGroup, new List<decimal>());
                            evalScoresAcrossMonths[es.EvaluatorID] = evalBucket;
                        }
                        evalBucket.Scores.Add(es.RawMonthSumOutOf100);
                    }

                    foreach (var grp in monthEvalScores.GroupBy(x => x.GroupID))
                    {
                        var firstG = grp.First();
                        decimal monthGroupAvg = grp.Average(x => x.RawMonthSumOutOf100);
                        if (!groupMonthlyScores.TryGetValue(grp.Key, out var grpBucket))
                        {
                            grpBucket = (firstG.GroupName, firstG.IsSystemGroup, new List<decimal>());
                            groupMonthlyScores[grp.Key] = grpBucket;
                        }
                        grpBucket.MonthAvgs.Add(monthGroupAvg);
                    }
                }

                var empGroupStats = new Dictionary<string, AnnualCellStat>(StringComparer.OrdinalIgnoreCase);
                foreach (var gEntry in groupMonthlyScores)
                {
                    string gKey = $"G_{gEntry.Key}";
                    decimal avg = Math.Round(gEntry.Value.MonthAvgs.Average(), 1, MidpointRounding.AwayFromZero);
                    empGroupStats[gKey] = new AnnualCellStat
                    {
                        AverageOut100 = avg,
                        MonthsCount = gEntry.Value.MonthAvgs.Count
                    };

                    if (!groupDefsByKey.ContainsKey(gKey))
                    {
                        groupDefsByKey[gKey] = new AnnualDynamicColumnDef
                        {
                            ColumnKey = gKey,
                            EntityId = gEntry.Key,
                            HeaderTitle = gEntry.Value.GroupName,
                            SubHeaderTitle = gEntry.Value.IsSys ? "(التزام تلقائي)" : "(مجموعة مقيمين)",
                            IsSystemGroup = gEntry.Value.IsSys,
                            SortPriority = gEntry.Value.IsSys ? 100 + gEntry.Key : gEntry.Key
                        };
                    }
                }

                var empEvalStats = new Dictionary<string, AnnualCellStat>(StringComparer.OrdinalIgnoreCase);
                var empEvalSummaryList = new List<EmployeeEvaluatorAnnualStatDto>();

                foreach (var eEntry in evalScoresAcrossMonths)
                {
                    string eKey = $"E_{eEntry.Key}";
                    decimal avg = Math.Round(eEntry.Value.Scores.Average(), 1, MidpointRounding.AwayFromZero);
                    int mCnt = eEntry.Value.Scores.Count;

                    empEvalStats[eKey] = new AnnualCellStat
                    {
                        AverageOut100 = avg,
                        MonthsCount = mCnt
                    };

                    empEvalSummaryList.Add(new EmployeeEvaluatorAnnualStatDto
                    {
                        EvaluatorID = eEntry.Key,
                        EvaluatorName = eEntry.Value.EvalName,
                        GroupID = eEntry.Value.GroupId,
                        GroupName = eEntry.Value.GroupName,
                        IsSystemGroup = eEntry.Value.IsSys,
                        MonthsCount = mCnt,
                        AverageScoreOut100 = avg
                    });

                    if (!evalDefsByKey.ContainsKey(eKey))
                    {
                        evalDefsByKey[eKey] = new AnnualDynamicColumnDef
                        {
                            ColumnKey = eKey,
                            EntityId = eEntry.Key,
                            HeaderTitle = eEntry.Value.EvalName,
                            SubHeaderTitle = $"({eEntry.Value.GroupName})",
                            IsSystemGroup = eEntry.Value.IsSys,
                            SortPriority = (eEntry.Value.IsSys ? 10000 : eEntry.Value.GroupId * 100) + eEntry.Key
                        };
                    }
                }

                decimal annualAvg = Math.Round(timeline.Average(t => t.MonthlyWeightedAverage), 2, MidpointRounding.AwayFromZero);
                decimal totalIncentive = timeline.Sum(t => t.IncentiveAmount);

                decimal? trendDelta = null;
                if (timeline.Count >= 2)
                {
                    int half = timeline.Count / 2;
                    decimal firstHalfAvg = timeline.Take(half).Average(t => t.MonthlyWeightedAverage);
                    decimal secondHalfAvg = timeline.Skip(timeline.Count - half).Average(t => t.MonthlyWeightedAverage);
                    trendDelta = Math.Round(secondHalfAvg - firstHalfAvg, 1, MidpointRounding.AwayFromZero);
                }

                string tooltipText = string.Join(
                    "\n",
                    timeline.Select(t => $"• {t.MonthLabel}: {t.MonthlyWeightedAverage:0.##}%  ({t.IncentiveAmount:N0} ريال)"));

                allEmployeeRows.Add(new AnnualEmployeeRowDto
                {
                    EmployeeID = empId,
                    SystemName = meta.SystemName,
                    EvaluationName = meta.EvaluationName,
                    BranchID = meta.BranchID,
                    BranchName = meta.BranchName,
                    CategoryID = meta.CategoryID,
                    CategoryName = meta.CategoryName,
                    JobTitle = meta.JobTitle,
                    JobTypeName = meta.JobTypeName,
                    HasIncentive = meta.HasIncentive,
                    IsContinuing = effectiveIsContinuing,
                    EvaluatedMonthsCount = timeline.Count,
                    EvaluatedMonthsTooltip = tooltipText,
                    AnnualAverageScore = annualAvg,
                    TrendDelta = trendDelta,
                    TotalAnnualIncentive = totalIncentive,
                    GroupStatsByKey = empGroupStats,
                    EvaluatorStatsByKey = empEvalStats,
                    MonthlyTimeline = timeline,
                    EvaluatorSummaries = empEvalSummaryList
                        .OrderBy(x => x.IsSystemGroup ? 1 : 0)
                        .ThenBy(x => x.GroupName)
                        .ThenBy(x => x.EvaluatorName)
                        .ToList()
                });
            }

            summary.AllGroupColumns = groupDefsByKey.Values
                .OrderBy(c => c.IsSystemGroup ? 1 : 0)
                .ThenBy(c => c.SortPriority)
                .ThenBy(c => c.HeaderTitle)
                .ToList();

            summary.AllEvaluatorColumns = evalDefsByKey.Values
                .OrderBy(c => c.IsSystemGroup ? 1 : 0)
                .ThenBy(c => c.SortPriority)
                .ThenBy(c => c.HeaderTitle)
                .ToList();

            summary.Rows = allEmployeeRows
                .OrderByDescending(r => r.AnnualAverageScore)
                .ThenBy(r => r.BranchName)
                .ThenBy(r => r.EvaluationName)
                .ToList();

            for (int i = 0; i < summary.Rows.Count; i++)
            {
                summary.Rows[i].RowNumber = i + 1;
            }

            return summary;
        }

        /// <summary>
        /// فلترة لحظية في الذاكرة (&lt; 5ms) مع إظهار أعمدة المجموعات/المقيمين الذين قيّموا الموظفين المعروضين فقط.
        /// </summary>
        public static AnnualPerformanceReportSummary FilterAnnualSummaryInMemory(
            AnnualPerformanceReportSummary fullSummary,
            int? branchId,
            IReadOnlySet<int>? selectedCategoryIds,
            string? searchQuery,
            bool includeDiscontinued,
            AnnualColumnMode columnMode)
        {
            string cleanSearch = NormalizeArabicSearch(searchQuery);
            IEnumerable<AnnualEmployeeRowDto> query = fullSummary.Rows;

            if (!includeDiscontinued)
            {
                query = query.Where(r => r.IsContinuing);
            }

            if (branchId.HasValue && branchId.Value > 0)
            {
                query = query.Where(r => r.BranchID == branchId.Value);
            }

            if (selectedCategoryIds != null)
            {
                query = query.Where(r => selectedCategoryIds.Contains(r.CategoryID));
            }

            if (!string.IsNullOrEmpty(cleanSearch))
            {
                query = query.Where(r =>
                    NormalizeArabicSearch(r.EvaluationName).Contains(cleanSearch, StringComparison.OrdinalIgnoreCase) ||
                    NormalizeArabicSearch(r.SystemName).Contains(cleanSearch, StringComparison.OrdinalIgnoreCase) ||
                    NormalizeArabicSearch(r.JobTitle).Contains(cleanSearch, StringComparison.OrdinalIgnoreCase) ||
                    NormalizeArabicSearch(r.JobTypeName).Contains(cleanSearch, StringComparison.OrdinalIgnoreCase) ||
                    NormalizeArabicSearch(r.CategoryName).Contains(cleanSearch, StringComparison.OrdinalIgnoreCase));
            }

            var filteredList = query.ToList();
            for (int i = 0; i < filteredList.Count; i++)
            {
                filteredList[i].RowNumber = i + 1;
            }

            List<AnnualDynamicColumnDef> visibleCols;
            if (columnMode == AnnualColumnMode.EvaluatorGroups)
            {
                var usedGroupKeys = filteredList
                    .SelectMany(r => r.GroupStatsByKey.Keys)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                visibleCols = fullSummary.AllGroupColumns
                    .Where(c => usedGroupKeys.Contains(c.ColumnKey))
                    .ToList();
            }
            else
            {
                var usedEvalKeys = filteredList
                    .SelectMany(r => r.EvaluatorStatsByKey.Keys)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                visibleCols = fullSummary.AllEvaluatorColumns
                    .Where(c => usedEvalKeys.Contains(c.ColumnKey))
                    .ToList();
            }

            return new AnnualPerformanceReportSummary
            {
                FromYear = fullSummary.FromYear,
                FromMonth = fullSummary.FromMonth,
                ToYear = fullSummary.ToYear,
                ToMonth = fullSummary.ToMonth,
                OnlyClosedMonths = fullSummary.OnlyClosedMonths,
                IncludeDiscontinued = includeDiscontinued,
                ColumnMode = columnMode,
                ActiveMonthsInPeriod = fullSummary.ActiveMonthsInPeriod,
                AllGroupColumns = fullSummary.AllGroupColumns,
                AllEvaluatorColumns = fullSummary.AllEvaluatorColumns,
                VisibleDynamicColumns = visibleCols,
                Rows = filteredList
            };
        }

        // =====================================================================
        // تصدير التقرير السنوي إلى Excel (3 أوراق: 1. مجموعات المقيمين، 2. أسماء المقيمين، 3. تفاصيل تطور الشهور)
        // =====================================================================
        private static void PopulateAnnualEvaluatorsSheet(
            XLWorkbook wb,
            string sheetName,
            string bannerTitle,
            string dynHeaderHex,
            AnnualPerformanceReportSummary report,
            List<AnnualDynamicColumnDef> dynCols)
        {
            var ws = wb.Worksheets.Add(sheetName);
            ws.RightToLeft = true;

            int totalCols = 6 + dynCols.Count + 4;

            ws.Cell(1, 1).Value = bannerTitle;
            ws.Range(1, 1, 1, totalCols).Merge();
            ws.Cell(1, 1).Style.Font.Bold = true;
            ws.Cell(1, 1).Style.Font.FontSize = 14;
            ws.Cell(1, 1).Style.Font.FontColor = XLColor.FromHtml("#1E3A8A");
            ws.Cell(1, 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#EFF6FF");
            ws.Cell(1, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            ws.Cell(1, 1).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            ws.Row(1).Height = 30;

            var headers = new List<string>
            {
                "م",
                "اسم الموظف",
                "الفرع",
                "الفئة",
                "الوظيفة ونوعها",
                "الأشهر المقيّمة"
            };
            foreach (var dc in dynCols)
            {
                headers.Add(string.IsNullOrWhiteSpace(dc.SubHeaderTitle)
                    ? dc.HeaderTitle
                    : $"{dc.HeaderTitle}\n{dc.SubHeaderTitle}");
            }
            headers.Add("متوسط الأداء السنوي %");
            headers.Add("اتجاه المستوى");
            headers.Add("التقدير العام");
            headers.Add("إجمالي الحوافز بالسنة");

            for (int c = 0; c < headers.Count; c++)
            {
                var cell = ws.Cell(2, c + 1);
                cell.Value = headers[c];
                cell.Style.Font.Bold = true;
                cell.Style.Font.FontSize = 11;
                cell.Style.Font.FontColor = XLColor.White;
                cell.Style.Fill.BackgroundColor = (c >= 6 && c < 6 + dynCols.Count)
                    ? XLColor.FromHtml(dynHeaderHex)
                    : XLColor.FromHtml("#0F172A");
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                cell.Style.Alignment.WrapText = true;
                cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            }
            ws.Row(2).Height = 34;

            int rIdx = 3;
            foreach (var r in report.Rows)
            {
                int col = 1;
                ws.Cell(rIdx, col++).Value = r.RowNumber;
                ws.Cell(rIdx, col++).Value = r.EvaluationName;
                ws.Cell(rIdx, col++).Value = r.BranchName;
                ws.Cell(rIdx, col++).Value = r.CategoryName;
                ws.Cell(rIdx, col++).Value = r.FullJobDisplay;
                ws.Cell(rIdx, col++).Value = r.EvaluatedMonthsDisplay;

                foreach (var dc in dynCols)
                {
                    var cell = ws.Cell(rIdx, col++);
                    cell.Value = r[dc.ColumnKey];
                    cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                }

                int avgCol = col++;
                ws.Cell(rIdx, avgCol).Value = r.AnnualAverageScore;
                ws.Cell(rIdx, avgCol).Style.NumberFormat.Format = "0.00\"%\"";
                ws.Cell(rIdx, avgCol).Style.Font.Bold = true;
                ws.Cell(rIdx, avgCol).Style.Fill.BackgroundColor = XLColor.FromHtml(r.GradeBgHex);
                ws.Cell(rIdx, avgCol).Style.Font.FontColor = XLColor.FromHtml(r.GradeFgHex);

                int trendCol = col++;
                ws.Cell(rIdx, trendCol).Value = r.TrendDisplay;
                ws.Cell(rIdx, trendCol).Style.Font.Bold = true;
                ws.Cell(rIdx, trendCol).Style.Font.FontColor = XLColor.FromHtml(r.TrendFgHex);

                int gradeCol = col++;
                ws.Cell(rIdx, gradeCol).Value = r.GradeText;
                ws.Cell(rIdx, gradeCol).Style.Font.Bold = true;
                ws.Cell(rIdx, gradeCol).Style.Fill.BackgroundColor = XLColor.FromHtml(r.GradeBgHex);
                ws.Cell(rIdx, gradeCol).Style.Font.FontColor = XLColor.FromHtml(r.GradeFgHex);

                int incCol = col++;
                ws.Cell(rIdx, incCol).Value = r.TotalAnnualIncentive;
                ws.Cell(rIdx, incCol).Style.NumberFormat.Format = "#,##0";
                ws.Cell(rIdx, incCol).Style.Font.Bold = true;

                for (int c = 1; c <= totalCols; c++)
                {
                    var cell = ws.Cell(rIdx, c);
                    cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                    cell.Style.Border.OutsideBorderColor = XLColor.FromHtml("#CBD5E1");
                    cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                    if (c == 1 || c >= 6)
                        cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                }

                rIdx++;
            }

            // صف الملخص السفلي
            ws.Cell(rIdx, 1).Value = $"المتوسط العام والإجمالي ({report.TotalEvaluatedEmployees} موظف)";
            ws.Range(rIdx, 1, rIdx, 6 + dynCols.Count).Merge();
            ws.Cell(rIdx, 6 + dynCols.Count + 1).Value = report.SchoolOverallAnnualAverage;
            ws.Cell(rIdx, 6 + dynCols.Count + 1).Style.NumberFormat.Format = "0.00\"%\"";
            ws.Cell(rIdx, totalCols).Value = report.TotalAnnualIncentivesPayout;
            ws.Cell(rIdx, totalCols).Style.NumberFormat.Format = "#,##0";

            var sumRange = ws.Range(rIdx, 1, rIdx, totalCols);
            sumRange.Style.Font.Bold = true;
            sumRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#EFF6FF");
            sumRange.Style.Border.OutsideBorder = XLBorderStyleValues.Medium;

            ws.SheetView.FreezeRows(2);
            ws.SheetView.FreezeColumns(2);
            ws.Columns().AdjustToContents(2, rIdx, 10, 34);
        }

        public void ExportAnnualReportToExcel(AnnualPerformanceReportSummary report, string filePath)
        {
            using var wb = new XLWorkbook();

            var usedGroupKeys = report.Rows
                .SelectMany(r => r.GroupStatsByKey.Keys)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var groupCols = report.AllGroupColumns
                .Where(c => usedGroupKeys.Contains(c.ColumnKey))
                .ToList();

            var usedEvalKeys = report.Rows
                .SelectMany(r => r.EvaluatorStatsByKey.Keys)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var individualEvalCols = report.AllEvaluatorColumns
                .Where(c => usedEvalKeys.Contains(c.ColumnKey))
                .ToList();

            // -----------------------------------------------------------------
            // الورقة الأولى: الأداء السنوي ومجموعات المقيمين
            // -----------------------------------------------------------------
            PopulateAnnualEvaluatorsSheet(
                wb,
                sheetName: "الأداء السنوي ومجموعات المقيمين",
                bannerTitle: $"كشف متوسط الأداء السنوي ومجموعات المقيمين — ({report.PeriodRangeTitle})",
                dynHeaderHex: "#1E40AF",
                report: report,
                dynCols: groupCols);

            // -----------------------------------------------------------------
            // الورقة الثانية: الأداء السنوي وأسماء المقيمين الأفراد
            // -----------------------------------------------------------------
            PopulateAnnualEvaluatorsSheet(
                wb,
                sheetName: "الأداء السنوي وأسماء المقيمين",
                bannerTitle: $"كشف متوسط الأداء السنوي وأسماء المقيمين الأفراد — ({report.PeriodRangeTitle})",
                dynHeaderHex: "#4338CA",
                report: report,
                dynCols: individualEvalCols);

            // -----------------------------------------------------------------
            // الورقة الثالثة: تفاصيل تطور الشهور جنباً إلى جنب
            // -----------------------------------------------------------------
            var ws3 = wb.Worksheets.Add("تفاصيل تطور الشهور");
            ws3.RightToLeft = true;

            var months = report.ActiveMonthsInPeriod;
            int totalCols3 = 5 + months.Count + 5;

            ws3.Cell(1, 1).Value = $"تفاصيل تطور المعدل الشهري للموظفين عبر الشهور — ({report.PeriodRangeTitle})";
            ws3.Range(1, 1, 1, totalCols3).Merge();
            ws3.Cell(1, 1).Style.Font.Bold = true;
            ws3.Cell(1, 1).Style.Font.FontSize = 14;
            ws3.Cell(1, 1).Style.Font.FontColor = XLColor.FromHtml("#065F46");
            ws3.Cell(1, 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#ECFDF5");
            ws3.Cell(1, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            ws3.Cell(1, 1).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            ws3.Row(1).Height = 30;

            var headers3 = new List<string> { "م", "اسم الموظف", "الفرع", "الفئة", "الوظيفة ونوعها" };
            foreach (var mh in months)
            {
                headers3.Add(mh.ShortTitle);
            }
            headers3.Add("الأشهر المقيّمة");
            headers3.Add("متوسط الأداء السنوي %");
            headers3.Add("اتجاه المستوى");
            headers3.Add("التقدير العام");
            headers3.Add("إجمالي الحوافز بالسنة");

            for (int c = 0; c < headers3.Count; c++)
            {
                var cell = ws3.Cell(2, c + 1);
                cell.Value = headers3[c];
                cell.Style.Font.Bold = true;
                cell.Style.Font.FontColor = XLColor.White;
                cell.Style.Fill.BackgroundColor = (c >= 5 && c < 5 + months.Count)
                    ? XLColor.FromHtml("#047857")
                    : XLColor.FromHtml("#0F172A");
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                cell.Style.Alignment.WrapText = true;
                cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            }
            ws3.Row(2).Height = 30;

            int rIdx3 = 3;
            foreach (var r in report.Rows)
            {
                int col = 1;
                ws3.Cell(rIdx3, col++).Value = r.RowNumber;
                ws3.Cell(rIdx3, col++).Value = r.EvaluationName;
                ws3.Cell(rIdx3, col++).Value = r.BranchName;
                ws3.Cell(rIdx3, col++).Value = r.CategoryName;
                ws3.Cell(rIdx3, col++).Value = r.FullJobDisplay;

                var monthLookup = r.MonthlyTimeline.ToDictionary(m => m.PeriodKey, m => m.MonthlyWeightedAverage);
                foreach (var mh in months)
                {
                    var cell = ws3.Cell(rIdx3, col++);
                    if (monthLookup.TryGetValue(mh.PeriodKey, out decimal mAvg))
                    {
                        cell.Value = mAvg;
                        cell.Style.NumberFormat.Format = "0.0\"%\"";
                        cell.Style.Font.Bold = true;
                    }
                    else
                    {
                        cell.Value = "—";
                        cell.Style.Font.FontColor = XLColor.FromHtml("#94A3B8");
                    }
                }

                ws3.Cell(rIdx3, col++).Value = r.EvaluatedMonthsDisplay;

                int avgCol3 = col++;
                ws3.Cell(rIdx3, avgCol3).Value = r.AnnualAverageScore;
                ws3.Cell(rIdx3, avgCol3).Style.NumberFormat.Format = "0.00\"%\"";
                ws3.Cell(rIdx3, avgCol3).Style.Font.Bold = true;
                ws3.Cell(rIdx3, avgCol3).Style.Fill.BackgroundColor = XLColor.FromHtml(r.GradeBgHex);
                ws3.Cell(rIdx3, avgCol3).Style.Font.FontColor = XLColor.FromHtml(r.GradeFgHex);

                ws3.Cell(rIdx3, col++).Value = r.TrendDisplay;
                ws3.Cell(rIdx3, col++).Value = r.GradeText;

                int incCol3 = col++;
                ws3.Cell(rIdx3, incCol3).Value = r.TotalAnnualIncentive;
                ws3.Cell(rIdx3, incCol3).Style.NumberFormat.Format = "#,##0";

                for (int c = 1; c <= totalCols3; c++)
                {
                    var cell = ws3.Cell(rIdx3, c);
                    cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                    cell.Style.Border.OutsideBorderColor = XLColor.FromHtml("#CBD5E1");
                    cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                    if (c == 1 || c >= 6)
                        cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                }

                rIdx3++;
            }

            ws3.SheetView.FreezeRows(2);
            ws3.SheetView.FreezeColumns(2);
            ws3.Columns().AdjustToContents(2, rIdx3, 10, 32);

            wb.SaveAs(filePath);
        }

        // =====================================================================
        // تصدير التقرير السنوي العام إلى PDF (A4 أفقي)
        // =====================================================================
        public void ExportAnnualReportToPdf(AnnualPerformanceReportSummary report, string filePath)
        {
            // لضمان عدم تجاوز عرض ورقة A4 الأفقية في حال كان وضع الأفراد يحتوي على عشرات الأعمدة، نستخدم أعمدة المجموعات تلقائياً إذا زادت الأعمدة عن 8
            bool useGroupColsFallback = report.VisibleDynamicColumns.Count > 8 && report.AllGroupColumns.Count > 0;
            var pdfDynCols = useGroupColsFallback
                ? report.AllGroupColumns
                    .Where(gc => report.Rows.Any(r => r.GroupStatsByKey.ContainsKey(gc.ColumnKey)))
                    .Take(8)
                    .ToList()
                : report.VisibleDynamicColumns.Take(8).ToList();

            float baseFont = pdfDynCols.Count >= 6 ? 8.0f : 8.8f;

            Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4.Landscape());
                    page.Margin(0.9f, Unit.Centimetre);
                    page.PageColor(Colors.White);
                    page.ContentFromRightToLeft();
                    page.DefaultTextStyle(x => x.FontFamily("Arial").FontSize(baseFont).FontColor(Colors.Grey.Darken4));

                    page.Header().PaddingBottom(6).BorderBottom(1.5f).BorderColor(Colors.Blue.Darken3).Row(row =>
                    {
                        row.RelativeItem().Column(col =>
                        {
                            col.Item().Text($"التقرير السنوي لمتوسط أداء الموظفين — ({report.PeriodRangeTitle})")
                               .FontSize(14).Bold().FontColor(Colors.Blue.Darken4);
                            col.Item().PaddingTop(2).Text(
                                $"الموظفون المقيّمون: {report.TotalEvaluatedEmployees}  |  متوسط المدرسة: {report.SchoolOverallAnnualAverage:0.##}%  |  المتميزين: {report.ExcellentCount}  |  جيد جداً: {report.VeryGoodCount}  |  مقبول: {report.AcceptableCount}  |  ضعيف: {report.WeakCount}  |  إجمالي الحوافز: {report.TotalAnnualIncentivesPayout:N0} ريال")
                               .FontSize(9.0f).SemiBold();
                        });

                        row.ConstantItem(130).AlignLeft().Column(col =>
                        {
                            col.Item().Text($"تاريخ الإصدار: {DateTime.Now:yyyy-MM-dd}").FontSize(8.5f);
                        });
                    });

                    page.Content().PaddingVertical(6).Column(mainCol =>
                    {
                        mainCol.Item().Table(table =>
                        {
                            table.ColumnsDefinition(cols =>
                            {
                                cols.ConstantColumn(22);    // م
                                cols.RelativeColumn(1.8f);  // اسم الموظف
                                cols.RelativeColumn(0.8f);  // الفرع
                                cols.RelativeColumn(0.9f);  // الفئة
                                cols.RelativeColumn(1.1f);  // الوظيفة
                                cols.ConstantColumn(40);    // الأشهر
                                foreach (var _ in pdfDynCols)
                                {
                                    cols.RelativeColumn(0.95f);
                                }
                                cols.ConstantColumn(48);    // المتوسط السنوي
                                cols.ConstantColumn(42);    // التقدير
                                cols.ConstantColumn(52);    // إجمالي الحوافز
                            });

                            table.Header(header =>
                            {
                                header.Cell().Element(PdfHeaderCell).Text("م");
                                header.Cell().Element(PdfHeaderCell).Text("اسم الموظف");
                                header.Cell().Element(PdfHeaderCell).Text("الفرع");
                                header.Cell().Element(PdfHeaderCell).Text("الفئة");
                                header.Cell().Element(PdfHeaderCell).Text("الوظيفة");
                                header.Cell().Element(PdfHeaderCell).Text("الأشهر");
                                foreach (var dc in pdfDynCols)
                                {
                                    header.Cell().Element(PdfHeaderCell).Text(dc.HeaderTitle);
                                }
                                header.Cell().Element(PdfHeaderCell).Text("المتوسط");
                                header.Cell().Element(PdfHeaderCell).Text("التقدير");
                                header.Cell().Element(PdfHeaderCell).Text("الحوافز");
                            });

                            foreach (var r in report.Rows)
                            {
                                table.Cell().Element(PdfBodyCell).AlignCenter().Text(r.RowNumber.ToString());
                                table.Cell().Element(PdfBodyCell).Text(r.EvaluationName).SemiBold();
                                table.Cell().Element(PdfBodyCell).AlignCenter().Text(r.BranchName);
                                table.Cell().Element(PdfBodyCell).AlignCenter().Text(r.CategoryName);
                                table.Cell().Element(PdfBodyCell).Text(r.FullJobDisplay);
                                table.Cell().Element(PdfBodyCell).AlignCenter().Text(r.EvaluatedMonthsDisplay);

                                foreach (var dc in pdfDynCols)
                                {
                                    table.Cell().Element(PdfBodyCell).AlignCenter().Text(r[dc.ColumnKey]);
                                }

                                table.Cell().Element(PdfBodyCell).AlignCenter().Text(r.AnnualAverageDisplay).Bold().FontColor(Colors.Blue.Darken3);
                                table.Cell().Element(PdfBodyCell).AlignCenter().Text(r.GradeText).Bold();
                                table.Cell().Element(PdfBodyCell).AlignCenter().Text(r.TotalAnnualIncentiveDisplay);
                            }
                        });

                        mainCol.Item().PaddingTop(14).Row(signRow =>
                        {
                            signRow.RelativeItem().AlignCenter().Text("إعداد الموارد البشرية / التقييم:\n\n.......................................").FontSize(9.5f).SemiBold();
                            signRow.RelativeItem().AlignCenter().Text("مراجعة الإدارة المالية:\n\n.......................................").FontSize(9.5f).SemiBold();
                            signRow.RelativeItem().AlignCenter().Text("اعتماد المدير العام:\n\n.......................................").FontSize(9.5f).SemiBold();
                        });
                    });

                    page.Footer().PaddingTop(4).BorderTop(0.5f).BorderColor(Colors.Grey.Lighten1).Row(row =>
                    {
                        row.RelativeItem().Text("نظام تقييم موظفي المدارس واحتساب الحوافز — التقرير السنوي الرسمي").FontSize(8f).FontColor(Colors.Grey.Darken2);
                        row.ConstantItem(90).AlignLeft().Text(txt =>
                        {
                            txt.Span("صفحة ").FontSize(8f);
                            txt.CurrentPageNumber().FontSize(8f).Bold();
                            txt.Span(" من ").FontSize(8f);
                            txt.TotalPages().FontSize(8f).Bold();
                        });
                    });
                });
            }).GeneratePdf(filePath);
        }

        // =====================================================================
        // طباعة بطاقة شهادة الأداء السنوي الفردية لموظف واحد (A4 طولي لملف الموظف)
        // =====================================================================
        public void ExportSingleEmployeeAnnualCardToPdf(
            AnnualEmployeeRowDto emp,
            string periodRangeTitle,
            string filePath)
        {
            Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(1.2f, Unit.Centimetre);
                    page.PageColor(Colors.White);
                    page.ContentFromRightToLeft();
                    page.DefaultTextStyle(x => x.FontFamily("Arial").FontSize(10f).FontColor(Colors.Grey.Darken4));

                    page.Header().PaddingBottom(10).BorderBottom(2f).BorderColor(Colors.Blue.Darken3).Row(row =>
                    {
                        row.RelativeItem().Column(col =>
                        {
                            col.Item().Text("بطاقة تقييم الأداء السنوي للموظف").FontSize(16).Bold().FontColor(Colors.Blue.Darken4);
                            col.Item().PaddingTop(3).Text($"الفترة التقييمية: {periodRangeTitle}").FontSize(10.5f).SemiBold();
                        });

                        row.ConstantItem(140).AlignLeft().Column(col =>
                        {
                            col.Item().Text($"تاريخ الإصدار: {DateTime.Now:yyyy-MM-dd}").FontSize(9.5f);
                        });
                    });

                    page.Content().PaddingVertical(10).Column(col =>
                    {
                        // 1. بطاقة بيانات الموظف والملخص العام
                        col.Item().Background(Colors.Grey.Lighten4).Border(1).BorderColor(Colors.Grey.Lighten1).Padding(10).Column(info =>
                        {
                            info.Item().Row(r =>
                            {
                                r.RelativeItem().Text($"اسم الموظف: {emp.EvaluationName}").FontSize(12).Bold().FontColor(Colors.Blue.Darken4);
                                r.RelativeItem().Text($"الفرع: {emp.BranchName}   |   الفئة: {emp.CategoryName}").SemiBold();
                            });
                            info.Item().PaddingTop(5).Row(r =>
                            {
                                r.RelativeItem().Text($"المسمى الوظيفي: {emp.FullJobDisplay}");
                                r.RelativeItem().Text($"الأشهر المقيّمة: {emp.EvaluatedMonthsDisplay}   |   اتجاه الأداء: {emp.TrendDisplay}");
                            });
                        });

                        col.Item().PaddingTop(8).Background(Colors.Blue.Lighten5).Border(1).BorderColor(Colors.Blue.Lighten2).Padding(10).Row(kpi =>
                        {
                            kpi.RelativeItem().AlignCenter().Text($"متوسط الأداء السنوي: {emp.AnnualAverageDisplay}").FontSize(12).Bold().FontColor(Colors.Blue.Darken4);
                            kpi.RelativeItem().AlignCenter().Text($"التقدير العام: {emp.GradeText}").FontSize(12).Bold().FontColor(Colors.Green.Darken3);
                            kpi.RelativeItem().AlignCenter().Text($"إجمالي الحوافز: {emp.TotalAnnualIncentive:N0} ريال").FontSize(11.5f).Bold();
                        });

                        // 2. جدول تطور الأداء شهراً بشهر
                        col.Item().PaddingTop(14).PaddingBottom(5).Text("أولاً: سجل تطور الأداء الشهري خلال الفترة").FontSize(12).Bold().FontColor(Colors.Blue.Darken4);

                        col.Item().Table(t1 =>
                        {
                            t1.ColumnsDefinition(c =>
                            {
                                c.ConstantColumn(28);
                                c.ConstantColumn(85);
                                c.ConstantColumn(70);
                                c.RelativeColumn();
                                c.ConstantColumn(55);
                                c.ConstantColumn(52);
                                c.ConstantColumn(65);
                            });

                            t1.Header(h =>
                            {
                                h.Cell().Element(PdfHeaderCell).Text("م");
                                h.Cell().Element(PdfHeaderCell).Text("الشهر");
                                h.Cell().Element(PdfHeaderCell).Text("الحالة");
                                h.Cell().Element(PdfHeaderCell).Text("تفصيل درجات المقيمين");
                                h.Cell().Element(PdfHeaderCell).Text("المعدل");
                                h.Cell().Element(PdfHeaderCell).Text("التقدير");
                                h.Cell().Element(PdfHeaderCell).Text("الحافز");
                            });

                            int idx = 1;
                            foreach (var m in emp.MonthlyTimeline)
                            {
                                t1.Cell().Element(PdfBodyCell).AlignCenter().Text((idx++).ToString());
                                t1.Cell().Element(PdfBodyCell).AlignCenter().Text(m.MonthLabel).SemiBold();
                                t1.Cell().Element(PdfBodyCell).AlignCenter().Text(m.IsMonthLocked ? "معتمد ومغلق" : "مكتمل").FontSize(8.5f);
                                t1.Cell().Element(PdfBodyCell).Text(m.BreakdownSummary).FontSize(8.5f);
                                t1.Cell().Element(PdfBodyCell).AlignCenter().Text(m.MonthlyAverageDisplay).Bold();
                                t1.Cell().Element(PdfBodyCell).AlignCenter().Text(m.GradeText);
                                t1.Cell().Element(PdfBodyCell).AlignCenter().Text($"{m.IncentiveAmount:N0}");
                            }
                        });

                        // 3. جدول متوسطات المقيمين
                        if (emp.EvaluatorSummaries.Count > 0)
                        {
                            col.Item().PaddingTop(14).PaddingBottom(5).Text("ثانياً: ملخص متوسط درجات الموظف لدى كل مقيم").FontSize(12).Bold().FontColor(Colors.Blue.Darken4);

                            col.Item().Table(t2 =>
                            {
                                t2.ColumnsDefinition(c =>
                                {
                                    c.ConstantColumn(30);
                                    c.RelativeColumn(1.2f);
                                    c.RelativeColumn(1.5f);
                                    c.ConstantColumn(80);
                                    c.ConstantColumn(90);
                                });

                                t2.Header(h =>
                                {
                                    h.Cell().Element(PdfHeaderCell).Text("م");
                                    h.Cell().Element(PdfHeaderCell).Text("مجموعة التقييم");
                                    h.Cell().Element(PdfHeaderCell).Text("اسم المقيم");
                                    h.Cell().Element(PdfHeaderCell).Text("عدد الأشهر");
                                    h.Cell().Element(PdfHeaderCell).Text("متوسط الدرجة %");
                                });

                                int idx2 = 1;
                                foreach (var ev in emp.EvaluatorSummaries)
                                {
                                    t2.Cell().Element(PdfBodyCell).AlignCenter().Text((idx2++).ToString());
                                    t2.Cell().Element(PdfBodyCell).Text(ev.GroupName);
                                    t2.Cell().Element(PdfBodyCell).Text(ev.EvaluatorName).SemiBold();
                                    t2.Cell().Element(PdfBodyCell).AlignCenter().Text(ev.MonthsDisplay);
                                    t2.Cell().Element(PdfBodyCell).AlignCenter().Text(ev.AverageDisplay).Bold().FontColor(Colors.Blue.Darken3);
                                }
                            });
                        }

                        col.Item().PaddingTop(24).Row(sign =>
                        {
                            sign.RelativeItem().AlignCenter().Text("شؤون الموظفين / التقييم:\n\n.......................................").SemiBold();
                            sign.RelativeItem().AlignCenter().Text("اعتماد إدارة المدرسة:\n\n.......................................").SemiBold();
                        });
                    });

                    page.Footer().PaddingTop(4).BorderTop(0.5f).BorderColor(Colors.Grey.Lighten1).Row(row =>
                    {
                        row.RelativeItem().Text("بطاقة أداء سنوية مستخرجة آلياً من نظام تقييم الموظفين والحوافز").FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                        row.ConstantItem(90).AlignLeft().Text(txt =>
                        {
                            txt.Span("صفحة ").FontSize(8.5f);
                            txt.CurrentPageNumber().FontSize(8.5f).Bold();
                            txt.Span(" من ").FontSize(8.5f);
                            txt.TotalPages().FontSize(8.5f).Bold();
                        });
                    });
                });
            }).GeneratePdf(filePath);
        }

        private static IContainer PdfHeaderCell(IContainer container)
        {
            return container
                .Border(0.6f)
                .BorderColor(Colors.Grey.Darken1)
                .Background(Colors.Blue.Lighten5)
                .PaddingVertical(4)
                .PaddingHorizontal(3)
                .AlignCenter()
                .AlignMiddle();
        }

        private static IContainer PdfBodyCell(IContainer container)
        {
            return container
                .Border(0.5f)
                .BorderColor(Colors.Grey.Lighten1)
                .PaddingVertical(3.5f)
                .PaddingHorizontal(3)
                .AlignMiddle();
        }
    }
}
