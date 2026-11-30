using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.SqlClient;

namespace SchoolEvaluationERP.Services
{
    public class DatabaseStatsSummary
    {
        public string DatabaseName { get; set; } = "SchoolEvaluationDB";
        public string ServerName { get; set; } = string.Empty;
        public int BranchesCount { get; set; }
        public int CategoriesCount { get; set; }
        public int EvaluatorsCount { get; set; }
        public int EmployeesCount { get; set; }
        public int TemplatesCount { get; set; }
        public int MonthlyRecordsCount { get; set; }
        public int UsersCount { get; set; }
    }

    public class ServerBackupFileItem
    {
        public int RowNumber { get; set; }
        public string FullServerPath { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string MonthFolderName { get; set; } = string.Empty;
        public string MonthFolderFullPath { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public long SizeBytes { get; set; }

        public bool IsClosedMonthArchive =>
            FileName.StartsWith("ClosedMonth_", StringComparison.OrdinalIgnoreCase) ||
            FileName.StartsWith("MonthClosed_", StringComparison.OrdinalIgnoreCase);

        public bool IsPreRestoreSafety =>
            FileName.StartsWith("PreRestore_Safety_", StringComparison.OrdinalIgnoreCase);

        public bool IsDailyAutoBackup =>
            FileName.StartsWith("DailyBackup_", StringComparison.OrdinalIgnoreCase);

        public string BackupTypeDisplay => IsClosedMonthArchive
            ? "🔒 إغلاق شهر معتمد"
            : (IsPreRestoreSafety
                ? "🛡 أمان قبل الاستعادة"
                : (IsDailyAutoBackup ? "📅 تلقائية يومية" : "⚡ يدوية على السيرفر"));

        public string BackupTypeBgHex => IsClosedMonthArchive
            ? "#FEF3C7"
            : (IsPreRestoreSafety
                ? "#EDE9FE"
                : (IsDailyAutoBackup ? "#ECFDF5" : "#EFF6FF"));

        public string BackupTypeFgHex => IsClosedMonthArchive
            ? "#92400E"
            : (IsPreRestoreSafety
                ? "#5B21B6"
                : (IsDailyAutoBackup ? "#047857" : "#1E40AF"));

        public string CreatedAtDisplay => CreatedAt == DateTime.MinValue
            ? "—"
            : CreatedAt.ToString("yyyy-MM-dd  hh:mm tt", CultureInfo.InvariantCulture);

        public string SizeDisplay => FormatBytes(SizeBytes);

        public static string FormatBytes(long bytes)
        {
            if (bytes <= 0) return "—";
            double mb = bytes / (1024.0 * 1024.0);
            if (mb >= 1024.0)
                return $"{mb / 1024.0:0.##} GB";
            if (mb >= 0.1)
                return $"{mb:0.##} MB";
            return $"{Math.Max(1.0, bytes / 1024.0):0.#} KB";
        }
    }

    public class ServerMonthFolderOption
    {
        public string FolderName { get; set; } = string.Empty;
        public string FolderFullPath { get; set; } = string.Empty;
        public int FilesCount { get; set; }
        public long TotalSizeBytes { get; set; }
        public bool IsAllOption { get; set; }

        public string DisplayText => IsAllOption
            ? $"كل مجلدات الشهور ({FilesCount} نسخة — {ServerBackupFileItem.FormatBytes(TotalSizeBytes)})"
            : $"📁 {FolderName}  ({FilesCount} نسخة — {ServerBackupFileItem.FormatBytes(TotalSizeBytes)})";
    }

    public class ServerAutoBackupOverview
    {
        public string EffectiveRootDir { get; set; } = string.Empty;
        public bool IsCustomRootDir { get; set; }
        public string ServerTodayDateKey { get; set; } = string.Empty;
        public string LastAutoBackupDateKey { get; set; } = string.Empty;
        public string LastAutoBackupStatusText { get; set; } = string.Empty;
        public bool IsTodayBackedUp => !string.IsNullOrWhiteSpace(ServerTodayDateKey) &&
            string.Equals(ServerTodayDateKey, LastAutoBackupDateKey, StringComparison.OrdinalIgnoreCase);
        public List<ServerBackupFileItem> Files { get; set; } = new();
        public List<ServerMonthFolderOption> MonthFolders { get; set; } = new();
    }

    public class PortableDatabaseSnapshot
    {
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public string CreatedBy { get; set; } = string.Empty;
        public string? IntegritySignature { get; set; }
        public List<Dictionary<string, object?>> Users { get; set; } = new();
        public List<Dictionary<string, object?>> UserPermissions { get; set; } = new();
        public List<Dictionary<string, object?>> Branches { get; set; } = new();
        public List<Dictionary<string, object?>> Categories { get; set; } = new();
        public List<Dictionary<string, object?>> MonthlyCategoryIncentives { get; set; } = new();
        public List<Dictionary<string, object?>> Jobs { get; set; } = new();
        public List<Dictionary<string, object?>> JobTypes { get; set; } = new();
        public List<Dictionary<string, object?>> EvaluatorGroups { get; set; } = new();
        public List<Dictionary<string, object?>> Evaluators { get; set; } = new();
        public List<Dictionary<string, object?>> CategoryEvaluatorGroups { get; set; } = new();
        public List<Dictionary<string, object?>> Employees { get; set; } = new();
        public List<Dictionary<string, object?>> EmployeeEvaluators { get; set; } = new();
        public List<Dictionary<string, object?>> Templates { get; set; } = new();
        public List<Dictionary<string, object?>> TemplateSheets { get; set; } = new();
        public List<Dictionary<string, object?>> SheetCriteria { get; set; } = new();
        public List<Dictionary<string, object?>> SheetEmployees { get; set; } = new();
        public List<Dictionary<string, object?>> EvaluationRecords { get; set; } = new();
        public List<Dictionary<string, object?>> EvaluationScores { get; set; } = new();
        public List<Dictionary<string, object?>> EvaluationEmployeeAdjustments { get; set; } = new();
        public List<Dictionary<string, object?>> SystemTemplateExcludedEmployees { get; set; } = new();
        public List<Dictionary<string, object?>> MonthlyCategoryEvaluatorGroups { get; set; } = new();
        public List<Dictionary<string, object?>> MonthlyEmployeeEvaluators { get; set; } = new();
        public List<Dictionary<string, object?>> MonthlyEmployeeSnapshots { get; set; } = new();
        public List<Dictionary<string, object?>> TemplateExcludedEmployees { get; set; } = new();
        public List<Dictionary<string, object?>> TemplateVersionExcludedEmployees { get; set; } = new();
        public List<Dictionary<string, object?>> TemplateAssignedUsers { get; set; } = new();
        public List<Dictionary<string, object?>> MonthlyEvaluatorTemplates { get; set; } = new();
        public List<Dictionary<string, object?>> SystemSettings { get; set; } = new();
        public List<Dictionary<string, object?>> MonthlyClosedReports { get; set; } = new();
    }

    public class DatabaseBackupService
    {
        private const string SettingKeyServerRootDir = "AutoBackupServerRootDir";
        private const string SettingKeyLastAutoDate = "LastAutoDailyBackupDate";
        private const string SettingKeyLastAutoStatus = "LastAutoDailyBackupStatus";

        private readonly string _connectionString;

        public DatabaseBackupService() : this(AppConfigService.ConnectionString) { }

        public DatabaseBackupService(string connectionString)
        {
            _connectionString = connectionString;
        }

        public static string BuildMonthlyFolderName(int year, int month)
        {
            string monthAr = IncentiveCalculatorService.GetArabicMonthName(month);
            return $"{year:0000}-{month:00}_{monthAr}";
        }

        private static string NormalizeServerDirectoryPath(string? rawPath)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                return string.Empty;

            string cleaned = rawPath.Trim().Trim('"').Replace('/', '\\');
            while (cleaned.Length > 3 && cleaned.EndsWith("\\", StringComparison.Ordinal))
            {
                cleaned = cleaned[..^1];
            }

            // إذا أدخل المستخدم رمز القرص فقط مثل D: أو D:\ نجعله مجلداً واضحاً داخل القرص
            if (cleaned.Length == 2 && cleaned[1] == ':')
            {
                cleaned += "\\SchoolERP_ServerBackups";
            }
            else if (cleaned.Length == 3 && cleaned[1] == ':' && cleaned[2] == '\\')
            {
                cleaned += "SchoolERP_ServerBackups";
            }

            return cleaned;
        }

        private class XpFileExistRow
        {
            public int FileExists { get; set; }
            public int IsDir { get; set; }
            public int ParentExists { get; set; }
        }

        private class XpDirTreeRow
        {
            public string subdirectory { get; set; } = string.Empty;
            public int depth { get; set; }
            public int file { get; set; }
        }

        private class DmFsFileRow
        {
            public string FullPath { get; set; } = string.Empty;
            public string FileName { get; set; } = string.Empty;
            public long SizeBytes { get; set; }
            public DateTime LastWriteTime { get; set; }
        }

        private class MsdbBackupMetaRow
        {
            public string PhysicalPath { get; set; } = string.Empty;
            public long SizeBytes { get; set; }
            public DateTime FinishDate { get; set; }
        }

        private static async Task<bool> ServerDirectoryExistsAsync(SqlConnection conn, string serverDirPath)
        {
            if (string.IsNullOrWhiteSpace(serverDirPath)) return false;

            if (Directory.Exists(serverDirPath))
                return true;

            // 1. الفحص الحديث الداعم لليونيكود والأسماء العربية بالكامل في SQL Server
            try
            {
                int? isDir = await conn.ExecuteScalarAsync<int?>(
                    "SELECT CAST(ISNULL(file_is_a_directory, 0) AS INT) FROM sys.dm_os_file_exists(@P);",
                    new { P = serverDirPath });
                if (isDir.HasValue)
                    return isDir.Value == 1;
            }
            catch { }

            // 2. الفحص عبر xp_dirtree على المجلد الأب (يدعم الأسماء العربية ولا يتطلب صلاحية VIEW SERVER STATE)
            try
            {
                string trimmed = serverDirPath.TrimEnd('\\');
                string? parentDir = Path.GetDirectoryName(trimmed);
                string leafName = Path.GetFileName(trimmed);
                if (!string.IsNullOrWhiteSpace(parentDir) && !string.IsNullOrWhiteSpace(leafName))
                {
                    var dirs = await conn.QueryAsync<XpDirTreeRow>(
                        "EXEC master.dbo.xp_dirtree @Dir, 1, 0;",
                        new { Dir = parentDir });
                    if (dirs.Any(d => string.Equals(d.subdirectory, leafName, StringComparison.OrdinalIgnoreCase)))
                        return true;
                }
            }
            catch { }

            // 3. مسار احتياطي عبر جدول مؤقت لتطابق الأعمدة في جميع إصدارات SQL Server
            try
            {
                int isDir = await conn.ExecuteScalarAsync<int>(@"
                    DECLARE @T TABLE (FileExists INT, IsDir INT, ParentExists INT);
                    INSERT INTO @T EXEC master.dbo.xp_fileexist @P;
                    SELECT ISNULL(MAX(IsDir), 0) FROM @T;",
                    new { P = serverDirPath });
                return isDir == 1;
            }
            catch
            {
                return false;
            }
        }

        private static async Task<bool> ServerFileExistsAsync(SqlConnection conn, string serverFilePath)
        {
            if (string.IsNullOrWhiteSpace(serverFilePath)) return false;

            if (File.Exists(serverFilePath))
                return true;

            try
            {
                int? exists = await conn.ExecuteScalarAsync<int?>(
                    "SELECT CAST(CASE WHEN file_exists = 1 AND file_is_a_directory = 0 THEN 1 ELSE 0 END AS INT) FROM sys.dm_os_file_exists(@P);",
                    new { P = serverFilePath });
                if (exists.HasValue)
                    return exists.Value == 1;
            }
            catch { }

            try
            {
                string? parentDir = Path.GetDirectoryName(serverFilePath);
                string fileName = Path.GetFileName(serverFilePath);
                if (!string.IsNullOrWhiteSpace(parentDir) && !string.IsNullOrWhiteSpace(fileName))
                {
                    var entries = await conn.QueryAsync<XpDirTreeRow>(
                        "EXEC master.dbo.xp_dirtree @Dir, 1, 1;",
                        new { Dir = parentDir });
                    if (entries.Any(e => e.file == 1 && string.Equals(e.subdirectory, fileName, StringComparison.OrdinalIgnoreCase)))
                        return true;
                }
            }
            catch { }

            try
            {
                int exists = await conn.ExecuteScalarAsync<int>(@"
                    DECLARE @T TABLE (FileExists INT, IsDir INT, ParentExists INT);
                    INSERT INTO @T EXEC master.dbo.xp_fileexist @P;
                    SELECT CASE WHEN MAX(FileExists) = 1 AND MAX(IsDir) = 0 THEN 1 ELSE 0 END FROM @T;",
                    new { P = serverFilePath });
                return exists == 1;
            }
            catch
            {
                return false;
            }
        }

        private static async Task<bool> EnsureServerDirectoryCreatedAsync(SqlConnection conn, string serverDirPath)
        {
            if (string.IsNullOrWhiteSpace(serverDirPath)) return false;
            try
            {
                await conn.ExecuteAsync("EXEC master.dbo.xp_create_subdir @Dir;", new { Dir = serverDirPath });
            }
            catch
            {
                try { Directory.CreateDirectory(serverDirPath); } catch { }
            }

            return await ServerDirectoryExistsAsync(conn, serverDirPath);
        }

        public static async Task<(string RootDir, bool IsCustom)> ResolveServerAutoBackupRootAsync(SqlConnection conn)
        {
            string? customDir = await conn.ExecuteScalarAsync<string?>(
                "SELECT SettingValue FROM dbo.SystemSettings WHERE SettingKey = @K",
                new { K = SettingKeyServerRootDir });

            string normalizedCustom = NormalizeServerDirectoryPath(customDir);
            if (!string.IsNullOrWhiteSpace(normalizedCustom))
            {
                if (await EnsureServerDirectoryCreatedAsync(conn, normalizedCustom))
                {
                    return (normalizedCustom, true);
                }
            }

            string? sqlDefaultBackupDir = await conn.ExecuteScalarAsync<string?>(
                "SELECT CONVERT(NVARCHAR(500), SERVERPROPERTY('InstanceDefaultBackupPath'))");

            string baseDir = NormalizeServerDirectoryPath(sqlDefaultBackupDir);
            if (string.IsNullOrWhiteSpace(baseDir))
            {
                string? mdfPath = await conn.ExecuteScalarAsync<string?>(
                    "SELECT TOP 1 physical_name FROM sys.database_files WHERE type = 0");
                if (!string.IsNullOrWhiteSpace(mdfPath))
                {
                    baseDir = NormalizeServerDirectoryPath(Path.GetDirectoryName(mdfPath));
                }
            }

            if (string.IsNullOrWhiteSpace(baseDir))
            {
                baseDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "SchoolEvaluationERP");
            }

            string defaultRoot = baseDir.EndsWith("SchoolERP_ServerBackups", StringComparison.OrdinalIgnoreCase)
                ? baseDir
                : $"{baseDir.TrimEnd('\\')}\\SchoolERP_ServerBackups";

            await EnsureServerDirectoryCreatedAsync(conn, defaultRoot);
            return (defaultRoot, false);
        }

        private static async Task ExecuteServerBakBackupCommandAsync(
            SqlConnection conn,
            string dbName,
            string fullTargetBakPath,
            string backupTitle)
        {
            string? edition = await conn.ExecuteScalarAsync<string?>(
                "SELECT CONVERT(NVARCHAR(128), SERVERPROPERTY('Edition'))");

            bool supportsCompression = !string.IsNullOrWhiteSpace(edition) &&
                !edition.Contains("Express", StringComparison.OrdinalIgnoreCase);

            string compressionClause = supportsCompression ? ", COMPRESSION" : string.Empty;
            string safeTitle = (backupTitle ?? $"{dbName} Auto Backup").Replace("'", "''");

            string backupSql = $@"
                BACKUP DATABASE [{dbName}]
                TO DISK = @DiskPath
                WITH FORMAT, INIT,
                     NAME = N'{safeTitle}',
                     SKIP, NOREWIND, NOUNLOAD{compressionClause};";

            try
            {
                await conn.ExecuteAsync(backupSql, new { DiskPath = fullTargetBakPath }, commandTimeout: 240);
            }
            catch (SqlException) when (supportsCompression)
            {
                // في حال كان إعداد السيرفر يمنع الضغط نعيد المحاولة فوراً بدون ضغط
                string fallbackSql = $@"
                    BACKUP DATABASE [{dbName}]
                    TO DISK = @DiskPath
                    WITH FORMAT, INIT,
                         NAME = N'{safeTitle}',
                         SKIP, NOREWIND, NOUNLOAD;";
                await conn.ExecuteAsync(fallbackSql, new { DiskPath = fullTargetBakPath }, commandTimeout: 240);
            }
        }

        private static async Task UpsertSystemSettingAsync(SqlConnection conn, string key, string value, SqlTransaction? tx = null)
        {
            await conn.ExecuteAsync(@"
                IF EXISTS (SELECT 1 FROM dbo.SystemSettings WHERE SettingKey = @K)
                    UPDATE dbo.SystemSettings SET SettingValue = @V, UpdatedAt = SYSDATETIME() WHERE SettingKey = @K;
                ELSE
                    INSERT INTO dbo.SystemSettings (SettingKey, SettingValue, UpdatedAt) VALUES (@K, @V, SYSDATETIME());",
                new { K = key, V = value }, tx);
        }

        /// <summary>
        /// تُستدعى تلقائياً في الخلفية عند دخول أول مستخدم للنظام في كل يوم جديد (حسب تاريخ السيرفر).
        /// تحفظ نسخة واحدة لليوم داخل مجلد الشهر الخاص بها على قرص السيرفر دون حذف أي نسخ قديمة.
        /// </summary>
        public static async Task TriggerDailyServerBackupOnFirstLoginAsync(string? connectionString = null)
        {
            string connStr = string.IsNullOrWhiteSpace(connectionString) ? AppConfigService.ConnectionString : connectionString;
            string triggeredBy = AuthService.CurrentSession?.FullName ?? "مستخدم النظام";

            try
            {
                var builder = new SqlConnectionStringBuilder(connStr);
                string dbName = string.IsNullOrWhiteSpace(builder.InitialCatalog) ? "SchoolEvaluationDB" : builder.InitialCatalog;

                using var conn = new SqlConnection(connStr);
                await DatabaseSchemaService.EnsureSchemaV2Async(conn);
                if (conn.State != ConnectionState.Open)
                    await conn.OpenAsync();

                DateTime serverNow = await conn.ExecuteScalarAsync<DateTime>("SELECT SYSDATETIME();");
                string todayKey = serverNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

                // حجز ذري (Atomic Lock) لضمان عدم تنفيذ النسخة مرتين إذا دخل موظفان في نفس الثانية صباحاً
                bool claimedToday = await conn.ExecuteScalarAsync<bool>(@"
                    SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;
                    BEGIN TRAN;
                    DECLARE @Claimed BIT = 0;
                    DECLARE @Cur NVARCHAR(100) = (
                        SELECT SettingValue
                        FROM dbo.SystemSettings WITH (UPDLOCK, HOLDLOCK)
                        WHERE SettingKey = @SettingKey
                    );
                    IF @Cur IS NULL
                    BEGIN
                        INSERT INTO dbo.SystemSettings (SettingKey, SettingValue, UpdatedAt)
                        VALUES (@SettingKey, @TodayKey, SYSDATETIME());
                        SET @Claimed = 1;
                    END
                    ELSE IF @Cur <> @TodayKey
                    BEGIN
                        UPDATE dbo.SystemSettings
                        SET SettingValue = @TodayKey, UpdatedAt = SYSDATETIME()
                        WHERE SettingKey = @SettingKey;
                        SET @Claimed = 1;
                    END
                    COMMIT TRAN;
                    SELECT @Claimed;",
                    new { SettingKey = SettingKeyLastAutoDate, TodayKey = todayKey });

                if (!claimedToday)
                    return;

                try
                {
                    var (rootDir, _) = await ResolveServerAutoBackupRootAsync(conn);
                    string monthFolderName = BuildMonthlyFolderName(serverNow.Year, serverNow.Month);
                    string monthDir = $"{rootDir.TrimEnd('\\')}\\{monthFolderName}";

                    await EnsureServerDirectoryCreatedAsync(conn, monthDir);

                    string fileName = $"DailyBackup_{todayKey}.bak";
                    string fullBakPath = $"{monthDir}\\{fileName}";

                    // إذا كان ملف اليوم موجوداً مسبقاً (مثلاً بعد استعادة نسخة سابقة في نفس اليوم) نحفظ ملفاً إضافياً بالوقت دون مسح السابق
                    if (await ServerFileExistsAsync(conn, fullBakPath))
                    {
                        fileName = $"DailyBackup_{todayKey}_{serverNow:HHmmss}.bak";
                        fullBakPath = $"{monthDir}\\{fileName}";
                    }

                    await ExecuteServerBakBackupCommandAsync(
                        conn,
                        dbName,
                        fullBakPath,
                        $"{dbName} Daily Auto Backup ({todayKey})");

                    string statusMsg = $"✔ حُفظت نسخة اليوم ({todayKey}) الساعة {serverNow:hh:mm tt} تلقائياً عند دخول ({triggeredBy}) في المجلد [{monthFolderName}].";
                    await UpsertSystemSettingAsync(conn, SettingKeyLastAutoStatus, statusMsg);
                }
                catch (Exception exInner)
                {
                    // إعادة تصفير تاريخ اليوم لكي يحاول النظام مجدداً في الدخول القادم مع تسجيل سبب التعذر لمدير النظام
                    await UpsertSystemSettingAsync(conn, SettingKeyLastAutoDate, string.Empty);
                    await UpsertSystemSettingAsync(conn, SettingKeyLastAutoStatus, $"⚠ تعذر أخذ النسخة اليومية ({todayKey}): {exInner.Message}");
                }
            }
            catch
            {
                // تعمل بصمت في الخلفية دون إزعاج المستخدم العادي بأي نافذة خطأ
            }
        }

        /// <summary>
        /// تُستدعى تلقائياً عند ضغط مدير النظام على (اعتماد وإغلاق الشهر نهائياً) لحفظ نسخة ذهبية دائمة داخل مجلد ذلك الشهر.
        /// </summary>
        public static async Task<(bool IsSuccess, string SavedServerPath)> TryCreateClosedMonthServerBackupAsync(
            string connectionString,
            int closedYear,
            int closedMonth,
            string lockedByName)
        {
            try
            {
                var builder = new SqlConnectionStringBuilder(connectionString);
                string dbName = string.IsNullOrWhiteSpace(builder.InitialCatalog) ? "SchoolEvaluationDB" : builder.InitialCatalog;

                using var conn = new SqlConnection(connectionString);
                if (conn.State != ConnectionState.Open)
                    await conn.OpenAsync();

                DateTime serverNow = await conn.ExecuteScalarAsync<DateTime>("SELECT SYSDATETIME();");
                var (rootDir, _) = await ResolveServerAutoBackupRootAsync(conn);

                string monthFolderName = BuildMonthlyFolderName(closedYear, closedMonth);
                string monthDir = $"{rootDir.TrimEnd('\\')}\\{monthFolderName}";
                await EnsureServerDirectoryCreatedAsync(conn, monthDir);

                string monthAr = IncentiveCalculatorService.GetArabicMonthName(closedMonth);
                string fileName = $"ClosedMonth_{closedYear:0000}-{closedMonth:00}_{monthAr}_{serverNow:yyyyMMdd_HHmmss}.bak";
                string fullBakPath = $"{monthDir}\\{fileName}";

                await ExecuteServerBakBackupCommandAsync(
                    conn,
                    dbName,
                    fullBakPath,
                    $"{dbName} Closed Month {closedYear}-{closedMonth:00} by {lockedByName}");

                return (true, fullBakPath);
            }
            catch
            {
                return (false, string.Empty);
            }
        }

        private static readonly byte[] ErpBackupHmacKey =
            Encoding.UTF8.GetBytes("SchoolEvaluationERP::PortableSnapshot::HMAC-SHA256::v2::9F4A7C2E81B5D036");

        private static string ComputeSnapshotHmacHex(string canonicalJson)
        {
            byte[] data = Encoding.UTF8.GetBytes(canonicalJson);
            byte[] mac = HMACSHA256.HashData(ErpBackupHmacKey, data);
            return Convert.ToHexString(mac);
        }

        private static PortableDatabaseSnapshot ValidateAndParseSignedSnapshot(string rawFileJson)
        {
            JsonObject? rootNode;
            try
            {
                rootNode = JsonNode.Parse(rawFileJson)?.AsObject();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"ملف النسخة الاحتياطية المحمولة تالف أو غير صالح للقراءة ({ex.Message}).");
            }

            if (rootNode == null)
                throw new InvalidOperationException("ملف النسخة الاحتياطية غير صالح.");

            string? providedSig = rootNode[nameof(PortableDatabaseSnapshot.IntegritySignature)]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(providedSig))
            {
                throw new InvalidOperationException(
                    "⛔ تم رفض الاستعادة أمنياً: ملف النسخة الخارجية (.erpbackup) غير مختوم ببصمة الحماية الرقمية أو تم العبث به خارج النظام.");
            }

            rootNode.Remove(nameof(PortableDatabaseSnapshot.IntegritySignature));
            string canonicalPayload = rootNode.ToJsonString();
            string expectedSig = ComputeSnapshotHmacHex(canonicalPayload);

            byte[] providedBytes;
            try { providedBytes = Convert.FromHexString(providedSig.Trim()); }
            catch { providedBytes = Array.Empty<byte>(); }

            byte[] expectedBytes = Convert.FromHexString(expectedSig);

            if (providedBytes.Length != expectedBytes.Length ||
                !CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes))
            {
                throw new InvalidOperationException(
                    "⛔ تم رفض الاستعادة أمنياً: تم اكتشاف تعديل يدوي خارج النظام على محتويات ملف النسخة الاحتياطية (.erpbackup) — بصمة التحقق الرقمية (SHA-256) غير مطابقة!");
            }

            return JsonSerializer.Deserialize<PortableDatabaseSnapshot>(canonicalPayload)
                ?? throw new InvalidOperationException("ملف النسخة الاحتياطية غير صالح.");
        }

        private static bool EnsureAdminPermission(out string errorMessage)
        {
            errorMessage = string.Empty;
            if (AuthService.CurrentSession == null)
            {
                errorMessage = "انتهت جلسة العمل، يرجى إعادة تسجيل الدخول.";
                return false;
            }
            if (!AuthService.CurrentSession.IsAdmin)
            {
                errorMessage = "عذراً، ميزة إنشاء واستعادة النسخة الاحتياطية لقاعدة البيانات مخصصة لمدير النظام (Admin) فقط.";
                return false;
            }
            return true;
        }

        private static bool EnsureSensitiveAdminUnlocked(out string errorMessage)
        {
            if (!EnsureAdminPermission(out errorMessage))
                return false;

            if (!AuthService.IsSensitiveBackupActionUnlocked())
            {
                errorMessage = "يرجى تأكيد كلمة مرور مدير النظام أولاً لتنفيذ عمليات الاستعادة أو الحذف.";
                return false;
            }
            return true;
        }

        private async Task<string?> CreateServerPreRestoreSafetyBakAsync(string? excludeSameServerBakPath = null)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(excludeSameServerBakPath) &&
                    Path.GetFileName(excludeSameServerBakPath).StartsWith("PreRestore_Safety_", StringComparison.OrdinalIgnoreCase))
                {
                    // إذا كان المدير يستعيد نسخة أمان ما قبل الاستعادة نفسها فلا نكرر إنشاء نسخة أمان أخرى فوقها
                    return null;
                }

                var builder = new SqlConnectionStringBuilder(_connectionString);
                string dbName = string.IsNullOrWhiteSpace(builder.InitialCatalog) ? "SchoolEvaluationDB" : builder.InitialCatalog;

                using var conn = new SqlConnection(_connectionString);
                if (conn.State != ConnectionState.Open)
                    await conn.OpenAsync();

                DateTime serverNow = await conn.ExecuteScalarAsync<DateTime>("SELECT SYSDATETIME();");
                var (rootDir, _) = await ResolveServerAutoBackupRootAsync(conn);
                string monthFolderName = BuildMonthlyFolderName(serverNow.Year, serverNow.Month);
                string monthDir = $"{rootDir.TrimEnd('\\')}\\{monthFolderName}";

                await EnsureServerDirectoryCreatedAsync(conn, monthDir);

                string safetyBakPath = $"{monthDir}\\PreRestore_Safety_{serverNow:yyyy-MM-dd_HH-mm-ss}.bak";
                await ExecuteServerBakBackupCommandAsync(
                    conn,
                    dbName,
                    safetyBakPath,
                    $"{dbName} Pre-Restore Safety Backup ({serverNow:yyyy-MM-dd HH:mm:ss})");

                return safetyBakPath;
            }
            catch
            {
                return null;
            }
        }

        public async Task<ServerAutoBackupOverview> GetServerAutoBackupOverviewAsync()
        {
            var overview = new ServerAutoBackupOverview();
            if (!EnsureAdminPermission(out _))
                return overview;

            using var conn = new SqlConnection(_connectionString);
            await DatabaseSchemaService.EnsureSchemaV2Async(conn);
            if (conn.State != ConnectionState.Open)
                await conn.OpenAsync();

            DateTime serverNow = await conn.ExecuteScalarAsync<DateTime>("SELECT SYSDATETIME();");
            overview.ServerTodayDateKey = serverNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            var (rootDir, isCustom) = await ResolveServerAutoBackupRootAsync(conn);
            overview.EffectiveRootDir = rootDir;
            overview.IsCustomRootDir = isCustom;

            overview.LastAutoBackupDateKey = await conn.ExecuteScalarAsync<string?>(
                "SELECT SettingValue FROM dbo.SystemSettings WHERE SettingKey = @K",
                new { K = SettingKeyLastAutoDate }) ?? string.Empty;

            overview.LastAutoBackupStatusText = await conn.ExecuteScalarAsync<string?>(
                "SELECT SettingValue FROM dbo.SystemSettings WHERE SettingKey = @K",
                new { K = SettingKeyLastAutoStatus }) ?? string.Empty;

            var discoveredFiles = await EnumerateServerBackupFilesAsync(conn, rootDir);

            var orderedFiles = discoveredFiles
                .OrderByDescending(f => f.CreatedAt)
                .ThenByDescending(f => f.MonthFolderName, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(f => f.FileName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            for (int i = 0; i < orderedFiles.Count; i++)
            {
                orderedFiles[i].RowNumber = i + 1;
            }

            overview.Files = orderedFiles;

            var folderOptions = new List<ServerMonthFolderOption>
            {
                new()
                {
                    IsAllOption = true,
                    FolderName = string.Empty,
                    FolderFullPath = rootDir,
                    FilesCount = orderedFiles.Count,
                    TotalSizeBytes = orderedFiles.Sum(f => f.SizeBytes)
                }
            };

            var groupedFolders = orderedFiles
                .GroupBy(f => f.MonthFolderName, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => new ServerMonthFolderOption
                {
                    IsAllOption = false,
                    FolderName = g.Key,
                    FolderFullPath = g.First().MonthFolderFullPath,
                    FilesCount = g.Count(),
                    TotalSizeBytes = g.Sum(x => x.SizeBytes)
                });

            folderOptions.AddRange(groupedFolders);
            overview.MonthFolders = folderOptions;

            return overview;
        }

        private static async Task<List<ServerBackupFileItem>> EnumerateServerBackupFilesAsync(SqlConnection conn, string rootDir)
        {
            var items = new List<ServerBackupFileItem>();
            if (string.IsNullOrWhiteSpace(rootDir))
                return items;

            string cleanRoot = rootDir.TrimEnd('\\');

            // 1. إذا كان البرنامج مفتوحاً على جهاز السيرفر نفسه نقرأ المجلدات مباشرة بأعلى سرعة ودقة
            if (Directory.Exists(cleanRoot))
            {
                try
                {
                    var rootInfo = new DirectoryInfo(cleanRoot);
                    foreach (var file in rootInfo.GetFiles("*.bak", SearchOption.AllDirectories))
                    {
                        string parentFull = file.DirectoryName ?? cleanRoot;
                        string monthFolder = string.Equals(parentFull.TrimEnd('\\'), cleanRoot, StringComparison.OrdinalIgnoreCase)
                            ? "الجذر الرئيسي"
                            : Path.GetFileName(parentFull.TrimEnd('\\'));

                        items.Add(new ServerBackupFileItem
                        {
                            FullServerPath = file.FullName,
                            FileName = file.Name,
                            MonthFolderName = monthFolder,
                            MonthFolderFullPath = parentFull,
                            SizeBytes = file.Length,
                            CreatedAt = file.LastWriteTime
                        });
                    }
                    return items;
                }
                catch { }
            }

            // 2. القراءة عن بُعد عبر شبكة LAN من خلال SQL Server مباشرة (SQL 2017+)
            try
            {
                var dmRows = (await conn.QueryAsync<DmFsFileRow>(@"
                    SELECT full_filesystem_path AS FullPath,
                           file_or_directory_name AS FileName,
                           CAST(ISNULL(size_in_bytes, 0) AS BIGINT) AS SizeBytes,
                           CAST(last_write_time AS DATETIME2) AS LastWriteTime
                    FROM sys.dm_os_enumerate_filesystem(@RootDir, N'*.bak')
                    WHERE is_directory = 0;",
                    new { RootDir = cleanRoot })).ToList();

                foreach (var r in dmRows)
                {
                    string parentFull = Path.GetDirectoryName(r.FullPath) ?? cleanRoot;
                    string monthFolder = string.Equals(parentFull.TrimEnd('\\'), cleanRoot, StringComparison.OrdinalIgnoreCase)
                        ? "الجذر الرئيسي"
                        : Path.GetFileName(parentFull.TrimEnd('\\'));

                    items.Add(new ServerBackupFileItem
                    {
                        FullServerPath = r.FullPath,
                        FileName = r.FileName,
                        MonthFolderName = monthFolder,
                        MonthFolderFullPath = parentFull,
                        SizeBytes = r.SizeBytes,
                        CreatedAt = r.LastWriteTime
                    });
                }

                return items;
            }
            catch
            {
                // 3. مسار احتياطي متوافق مع كافة إصدارات SQL Server (xp_dirtree + msdb) بدون صلاحية VIEW SERVER STATE
            }

            try
            {
                var msdbMap = new Dictionary<string, (long SizeBytes, DateTime FinishDate)>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    var metaRows = await conn.QueryAsync<MsdbBackupMetaRow>(@"
                        SELECT bmf.physical_device_name AS PhysicalPath,
                               CAST(MAX(ISNULL(bs.compressed_backup_size, bs.backup_size)) AS BIGINT) AS SizeBytes,
                               CAST(MAX(bs.backup_finish_date) AS DATETIME2) AS FinishDate
                        FROM msdb.dbo.backupset bs
                        INNER JOIN msdb.dbo.backupmediafamily bmf ON bs.media_set_id = bmf.media_set_id
                        WHERE bmf.physical_device_name LIKE @Pattern
                        GROUP BY bmf.physical_device_name;",
                        new { Pattern = $"{cleanRoot}\\%" });

                    foreach (var m in metaRows)
                    {
                        if (!string.IsNullOrWhiteSpace(m.PhysicalPath))
                            msdbMap[m.PhysicalPath] = (m.SizeBytes, m.FinishDate);
                    }
                }
                catch { }

                var level1 = (await conn.QueryAsync<XpDirTreeRow>(
                    "EXEC master.dbo.xp_dirtree @Dir, 1, 1;",
                    new { Dir = cleanRoot })).ToList();

                foreach (var entry in level1)
                {
                    if (entry.file == 1 && entry.subdirectory.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
                    {
                        string fullPath = $"{cleanRoot}\\{entry.subdirectory}";
                        msdbMap.TryGetValue(fullPath, out var meta);
                        items.Add(new ServerBackupFileItem
                        {
                            FullServerPath = fullPath,
                            FileName = entry.subdirectory,
                            MonthFolderName = "الجذر الرئيسي",
                            MonthFolderFullPath = cleanRoot,
                            SizeBytes = meta.SizeBytes,
                            CreatedAt = meta.FinishDate != default ? meta.FinishDate : TryParseDateFromFileName(entry.subdirectory)
                        });
                    }
                    else if (entry.file == 0 && !string.IsNullOrWhiteSpace(entry.subdirectory))
                    {
                        string subFolderFull = $"{cleanRoot}\\{entry.subdirectory}";
                        var subFiles = (await conn.QueryAsync<XpDirTreeRow>(
                            "EXEC master.dbo.xp_dirtree @Dir, 1, 1;",
                            new { Dir = subFolderFull })).ToList();

                        foreach (var sf in subFiles)
                        {
                            if (sf.file == 1 && sf.subdirectory.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
                            {
                                string fullPath = $"{subFolderFull}\\{sf.subdirectory}";
                                msdbMap.TryGetValue(fullPath, out var meta);
                                items.Add(new ServerBackupFileItem
                                {
                                    FullServerPath = fullPath,
                                    FileName = sf.subdirectory,
                                    MonthFolderName = entry.subdirectory,
                                    MonthFolderFullPath = subFolderFull,
                                    SizeBytes = meta.SizeBytes,
                                    CreatedAt = meta.FinishDate != default ? meta.FinishDate : TryParseDateFromFileName(sf.subdirectory)
                                });
                            }
                        }
                    }
                }
            }
            catch { }

            return items;
        }

        private static DateTime TryParseDateFromFileName(string fileName)
        {
            string stem = Path.GetFileNameWithoutExtension(fileName);
            foreach (var part in stem.Split('_'))
            {
                if (DateTime.TryParseExact(part, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    return d;
                if (DateTime.TryParseExact(part, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d2))
                    return d2;
            }
            return DateTime.MinValue;
        }

        public async Task<(bool IsSuccess, string Message, string EffectiveRoot)> SaveCustomServerBackupRootAsync(string? rawServerPath)
        {
            if (!EnsureAdminPermission(out string permErr))
                return (false, permErr, string.Empty);

            using var conn = new SqlConnection(_connectionString);
            await DatabaseSchemaService.EnsureSchemaV2Async(conn);
            if (conn.State != ConnectionState.Open)
                await conn.OpenAsync();

            if (string.IsNullOrWhiteSpace(rawServerPath))
            {
                await conn.ExecuteAsync(
                    "DELETE FROM dbo.SystemSettings WHERE SettingKey = @K",
                    new { K = SettingKeyServerRootDir });

                var (defRoot, _) = await ResolveServerAutoBackupRootAsync(conn);
                return (true, $"✔ تمت إعادة مسار النسخ التلقائي إلى المسار الافتراضي للسيرفر:\n{defRoot}", defRoot);
            }

            string normalized = NormalizeServerDirectoryPath(rawServerPath);
            if (normalized.Length < 4 || normalized[1] != ':' || normalized[2] != '\\')
            {
                return (false, "يرجى إدخال مسار مجلد محلي كامل وصحيح على قرص السيرفر (مثال: D:\\SchoolERP_Backups).", string.Empty);
            }

            if (!await EnsureServerDirectoryCreatedAsync(conn, normalized))
            {
                return (false,
                    $"تعذر على محرك SQL Server إنشاء أو الوصول إلى المسار المحدد على جهاز السيرفر:\n{normalized}\n\n" +
                    "• تأكد أن هذا القرص موجود فعلياً داخل جهاز السيرفر الرئيسي.\n" +
                    "• تأكد أن خدمة SQL Server تملك صلاحية الكتابة في هذا المجلد (أو اضغط «المسار الافتراضي للسيرفر»).",
                    string.Empty);
            }

            await UpsertSystemSettingAsync(conn, SettingKeyServerRootDir, normalized);
            return (true, $"✔ تم اعتماد وحفظ مجلد النسخ الاحتياطي التلقائي على السيرفر بنجاح:\n{normalized}", normalized);
        }

        public async Task<(bool IsSuccess, string Message)> CreateManualServerBackupNowAsync()
        {
            if (!EnsureAdminPermission(out string permErr))
                return (false, permErr);

            try
            {
                var builder = new SqlConnectionStringBuilder(_connectionString);
                string dbName = string.IsNullOrWhiteSpace(builder.InitialCatalog) ? "SchoolEvaluationDB" : builder.InitialCatalog;

                using var conn = new SqlConnection(_connectionString);
                await DatabaseSchemaService.EnsureSchemaV2Async(conn);
                if (conn.State != ConnectionState.Open)
                    await conn.OpenAsync();

                DateTime serverNow = await conn.ExecuteScalarAsync<DateTime>("SELECT SYSDATETIME();");
                string todayKey = serverNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

                var (rootDir, _) = await ResolveServerAutoBackupRootAsync(conn);
                string monthFolderName = BuildMonthlyFolderName(serverNow.Year, serverNow.Month);
                string monthDir = $"{rootDir.TrimEnd('\\')}\\{monthFolderName}";

                await EnsureServerDirectoryCreatedAsync(conn, monthDir);

                string dailyPath = $"{monthDir}\\DailyBackup_{todayKey}.bak";
                string targetBakPath = await ServerFileExistsAsync(conn, dailyPath)
                    ? $"{monthDir}\\ServerBackup_{serverNow:yyyy-MM-dd_HH-mm-ss}.bak"
                    : dailyPath;

                await ExecuteServerBakBackupCommandAsync(
                    conn,
                    dbName,
                    targetBakPath,
                    $"{dbName} Server Backup ({serverNow:yyyy-MM-dd HH:mm})");

                await UpsertSystemSettingAsync(conn, SettingKeyLastAutoDate, todayKey);
                await UpsertSystemSettingAsync(
                    conn,
                    SettingKeyLastAutoStatus,
                    $"✔ حُفظت نسخة السيرفر ({Path.GetFileName(targetBakPath)}) بتاريخ {todayKey} الساعة {serverNow:hh:mm tt} داخل [{monthFolderName}].");

                return (true, $"✔ تم حفظ النسخة الاحتياطية على السيرفر بنجاح داخل مجلد الشهر ({monthFolderName}):\n{targetBakPath}");
            }
            catch (Exception ex)
            {
                return (false, $"حدث خطأ أثناء حفظ النسخة على السيرفر:\n{ex.Message}");
            }
        }

        public async Task<(bool IsSuccess, string Message)> RestoreServerSideBackupAsync(string serverBakPath)
        {
            if (!EnsureSensitiveAdminUnlocked(out string permErr))
                return (false, permErr);

            if (string.IsNullOrWhiteSpace(serverBakPath))
                return (false, "مسار ملف النسخة الاحتياطية على السيرفر فارغ.");

            try
            {
                string? preservedCustomRoot = null;
                using (var preConn = new SqlConnection(_connectionString))
                {
                    await preConn.OpenAsync();
                    if (!await ServerFileExistsAsync(preConn, serverBakPath))
                    {
                        return (false, $"ملف النسخة الاحتياطية غير موجود على قرص السيرفر:\n{serverBakPath}");
                    }

                    preservedCustomRoot = await preConn.ExecuteScalarAsync<string?>(
                        "SELECT SettingValue FROM dbo.SystemSettings WHERE SettingKey = @K",
                        new { K = SettingKeyServerRootDir });
                }

                string? serverSafetyBakPath = await CreateServerPreRestoreSafetyBakAsync(excludeSameServerBakPath: serverBakPath);
                string? autoSafetyBackupPath = await CreateAutoSafetyBackupBeforeRestoreAsync();

                string safetyNote = !string.IsNullOrWhiteSpace(serverSafetyBakPath)
                    ? $"\n\n🛡 تم حفظ نسخة أمان تلقائية لبيانات السيرفر السابقة مباشرة على السيرفر:\n{serverSafetyBakPath}"
                    : (!string.IsNullOrWhiteSpace(autoSafetyBackupPath)
                        ? $"\n\n🛡 تم حفظ نسخة أمان تلقائية لبياناتك السابقة في:\n{autoSafetyBackupPath}"
                        : string.Empty);

                var builder = new SqlConnectionStringBuilder(_connectionString);
                string dbName = string.IsNullOrWhiteSpace(builder.InitialCatalog) ? "SchoolEvaluationDB" : builder.InitialCatalog;

                var masterBuilder = new SqlConnectionStringBuilder(_connectionString)
                {
                    InitialCatalog = "master",
                    Pooling = false
                };

                SqlConnection.ClearAllPools();

                using (var masterConn = new SqlConnection(masterBuilder.ConnectionString))
                {
                    await masterConn.OpenAsync();
                    try
                    {
                        string restoreSql = $@"
                            IF DB_ID(N'{dbName}') IS NOT NULL
                            BEGIN
                                ALTER DATABASE [{dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                            END

                            RESTORE DATABASE [{dbName}]
                            FROM DISK = @DiskPath
                            WITH REPLACE;

                            ALTER DATABASE [{dbName}] SET MULTI_USER;";

                        await masterConn.ExecuteAsync(restoreSql, new { DiskPath = serverBakPath }, commandTimeout: 240);
                    }
                    finally
                    {
                        try
                        {
                            await masterConn.ExecuteAsync($@"
                                IF DB_ID(N'{dbName}') IS NOT NULL
                                BEGIN
                                    ALTER DATABASE [{dbName}] SET MULTI_USER;
                                END");
                        }
                        catch { }
                    }
                }

                SqlConnection.ClearAllPools();

                using (var checkConn = new SqlConnection(_connectionString))
                {
                    await DatabaseSchemaService.ForceReverifySchemaAsync(checkConn);
                    if (checkConn.State != ConnectionState.Open)
                        await checkConn.OpenAsync();

                    if (!string.IsNullOrWhiteSpace(preservedCustomRoot))
                    {
                        await UpsertSystemSettingAsync(checkConn, SettingKeyServerRootDir, preservedCustomRoot);
                    }
                }

                return (true, $"تمت استعادة قاعدة البيانات ({dbName}) من نسخة السيرفر ({Path.GetFileName(serverBakPath)}) بنجاح!{safetyNote}");
            }
            catch (Exception ex)
            {
                return (false, $"حدث خطأ أثناء استعادة نسخة السيرفر:\n{ex.Message}");
            }
        }

        private static async Task<bool> TryDeleteSingleServerBakFileInternalAsync(SqlConnection conn, string serverFilePath)
        {
            if (string.IsNullOrWhiteSpace(serverFilePath))
                return false;

            if (File.Exists(serverFilePath))
            {
                try
                {
                    File.Delete(serverFilePath);
                    if (!File.Exists(serverFilePath))
                        return true;
                }
                catch { }
            }

            try
            {
                await conn.ExecuteAsync("EXEC master.sys.xp_delete_files @P;", new { P = serverFilePath });
            }
            catch { }

            if (!await ServerFileExistsAsync(conn, serverFilePath))
                return true;

            try
            {
                await conn.ExecuteAsync(
                    "EXEC master.dbo.xp_delete_file 0, @P, N'bak', N'2099-12-31T23:59:59', 0;",
                    new { P = serverFilePath });
            }
            catch { }

            return !await ServerFileExistsAsync(conn, serverFilePath);
        }

        public async Task<(bool IsSuccess, string Message)> DeleteServerBackupFileAsync(string serverFilePath)
        {
            if (!EnsureSensitiveAdminUnlocked(out string permErr))
                return (false, permErr);

            try
            {
                using var conn = new SqlConnection(_connectionString);
                await conn.OpenAsync();

                bool deleted = await TryDeleteSingleServerBakFileInternalAsync(conn, serverFilePath);
                if (!deleted)
                {
                    return (false,
                        $"تعذر حذف الملف من السيرفر عن بُعد:\n{serverFilePath}\n" +
                        "يرجى التأكد من عدم استخدام الملف أو حذفه من جهاز السيرفر مباشرة.");
                }

                string? parentDir = Path.GetDirectoryName(serverFilePath);
                if (!string.IsNullOrWhiteSpace(parentDir) && Directory.Exists(parentDir))
                {
                    try
                    {
                        if (Directory.GetFileSystemEntries(parentDir).Length == 0)
                            Directory.Delete(parentDir);
                    }
                    catch { }
                }

                return (true, $"✔ تم حذف ملف النسخة الاحتياطية ({Path.GetFileName(serverFilePath)}) من السيرفر بنجاح.");
            }
            catch (Exception ex)
            {
                return (false, $"حدث خطأ أثناء حذف النسخة:\n{ex.Message}");
            }
        }

        public async Task<(bool IsSuccess, string Message)> DeleteServerMonthFolderBackupsAsync(
            string monthFolderFullPath,
            string monthFolderDisplayName,
            bool keepClosedMonthArchives)
        {
            if (!EnsureSensitiveAdminUnlocked(out string permErr))
                return (false, permErr);

            try
            {
                using var conn = new SqlConnection(_connectionString);
                await conn.OpenAsync();

                var (rootDir, _) = await ResolveServerAutoBackupRootAsync(conn);
                var allFiles = await EnumerateServerBackupFilesAsync(conn, rootDir);
                var targetFiles = allFiles
                    .Where(f => string.Equals(f.MonthFolderFullPath.TrimEnd('\\'), monthFolderFullPath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    .Where(f => !keepClosedMonthArchives || !f.IsClosedMonthArchive)
                    .ToList();

                if (targetFiles.Count == 0)
                {
                    return (false, "لا توجد نسخ قابلة للحذف داخل مجلد هذا الشهر وفق الخيار المحدد.");
                }

                int deletedCount = 0;
                foreach (var f in targetFiles)
                {
                    if (await TryDeleteSingleServerBakFileInternalAsync(conn, f.FullServerPath))
                    {
                        deletedCount++;
                    }
                }

                // مسار إضافي للإصدارات الأقدم من SQL Server عند تفريغ مجلد الشهر بالكامل عن بُعد
                if (!keepClosedMonthArchives && deletedCount < targetFiles.Count)
                {
                    string folderWithSlash = monthFolderFullPath.TrimEnd('\\') + "\\";
                    try
                    {
                        await conn.ExecuteAsync(
                            "EXEC master.dbo.xp_delete_file 0, @Folder, N'bak', N'2099-12-31T23:59:59', 0;",
                            new { Folder = folderWithSlash });
                    }
                    catch { }

                    var remaining = (await EnumerateServerBackupFilesAsync(conn, rootDir))
                        .Count(f => string.Equals(f.MonthFolderFullPath.TrimEnd('\\'), monthFolderFullPath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
                    deletedCount = Math.Max(deletedCount, targetFiles.Count - remaining);
                }

                if (!keepClosedMonthArchives && Directory.Exists(monthFolderFullPath))
                {
                    try
                    {
                        if (Directory.GetFileSystemEntries(monthFolderFullPath).Length == 0)
                            Directory.Delete(monthFolderFullPath);
                    }
                    catch { }
                }

                if (deletedCount == 0)
                {
                    return (false, $"تعذر حذف ملفات المجلد ({monthFolderDisplayName}) عن بُعد. يرجى مراجعة صلاحيات خدمة SQL Server على المجلد.");
                }

                string keptNote = keepClosedMonthArchives
                    ? " (مع الاحتفاظ بنسخ إغلاق الشهر المعتمدة)"
                    : string.Empty;

                return (true, $"✔ تم تفريغ وحذف ({deletedCount}) نسخة احتياطية من مجلد الشهر ({monthFolderDisplayName}){keptNote} بنجاح.");
            }
            catch (Exception ex)
            {
                return (false, $"حدث خطأ أثناء تفريغ مجلد الشهر:\n{ex.Message}");
            }
        }

        public async Task<DatabaseStatsSummary> GetDatabaseStatsAsync()
        {
            var builder = new SqlConnectionStringBuilder(_connectionString);
            var stats = new DatabaseStatsSummary
            {
                DatabaseName = string.IsNullOrWhiteSpace(builder.InitialCatalog) ? "SchoolEvaluationDB" : builder.InitialCatalog,
                ServerName = builder.DataSource ?? "(localdb)\\MSSQLLocalDB"
            };

            using var conn = new SqlConnection(_connectionString);
            await DatabaseSchemaService.EnsureSchemaV2Async(conn);
            if (conn.State != ConnectionState.Open)
                await conn.OpenAsync();

            stats.BranchesCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM dbo.Branches WHERE IsActive = 1");
            stats.CategoriesCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM dbo.Categories WHERE IsActive = 1");
            stats.EvaluatorsCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM dbo.Evaluators WHERE IsActive = 1");
            stats.EmployeesCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM dbo.Employees WHERE IsActive = 1");
            stats.TemplatesCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM dbo.Templates WHERE IsCurrentVersion = 1 AND IsDeleted = 0");
            stats.MonthlyRecordsCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM dbo.EvaluationRecords");
            stats.UsersCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM dbo.Users");

            return stats;
        }

        public async Task<(bool IsSuccess, string Message)> CreateBackupAsync(string targetFilePath)
        {
            if (!EnsureAdminPermission(out string permErr))
                return (false, permErr);

            if (string.IsNullOrWhiteSpace(targetFilePath))
                return (false, "يرجى تحديد مسار واسم ملف النسخة الاحتياطية.");

            try
            {
                string? folder = Path.GetDirectoryName(targetFilePath);
                if (!string.IsNullOrWhiteSpace(folder) && !Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                var builder = new SqlConnectionStringBuilder(_connectionString);
                string dbName = string.IsNullOrWhiteSpace(builder.InitialCatalog) ? "SchoolEvaluationDB" : builder.InitialCatalog;

                if (targetFilePath.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        using var conn = new SqlConnection(_connectionString);
                        await conn.OpenAsync();

                        if (File.Exists(targetFilePath))
                        {
                            File.Delete(targetFilePath);
                        }

                        string backupSql = $@"
                            BACKUP DATABASE [{dbName}]
                            TO DISK = @DiskPath
                            WITH FORMAT, INIT,
                                 NAME = N'{dbName} Full Backup',
                                 SKIP, NOREWIND, NOUNLOAD, STATS = 10;";

                        await conn.ExecuteAsync(backupSql, new { DiskPath = targetFilePath }, commandTimeout: 180);

                        return (true, $"تم إنشاء النسخة الاحتياطية لقاعدة البيانات بنجاح في المسار المحدد:\n{targetFilePath}");
                    }
                    catch (SqlException)
                    {
                        using var conn = new SqlConnection(_connectionString);
                        await conn.OpenAsync();

                        string? serverDefaultBackupDir = await conn.ExecuteScalarAsync<string?>(
                            "SELECT CONVERT(NVARCHAR(500), SERVERPROPERTY('InstanceDefaultBackupPath'))");

                        if (!string.IsNullOrWhiteSpace(serverDefaultBackupDir) && Directory.Exists(serverDefaultBackupDir))
                        {
                            string tempBakPath = Path.Combine(serverDefaultBackupDir, $"{dbName}_Temp_{Guid.NewGuid():N}.bak");
                            string backupSql = $@"
                                BACKUP DATABASE [{dbName}]
                                TO DISK = @DiskPath
                                WITH FORMAT, INIT, NAME = N'{dbName} Full Backup';";

                            await conn.ExecuteAsync(backupSql, new { DiskPath = tempBakPath }, commandTimeout: 180);
                            File.Copy(tempBakPath, targetFilePath, overwrite: true);
                            try { File.Delete(tempBakPath); } catch { }

                            return (true, $"تم إنشاء النسخة الاحتياطية لقاعدة البيانات (.bak) بنجاح في المسار المحدد:\n{targetFilePath}");
                        }
                        throw;
                    }
                }

                await ExportPortableSnapshotAsync(targetFilePath);
                return (true, $"تم إنشاء النسخة الاحتياطية المحمولة الشاملة بنجاح في المسار المحدد:\n{targetFilePath}");
            }
            catch (Exception ex)
            {
                return (false, $"حدث خطأ أثناء إنشاء النسخة الاحتياطية:\n{ex.Message}");
            }
        }

        public async Task<(bool IsSuccess, string Message)> RestoreBackupAsync(string sourceFilePath)
        {
            if (!EnsureSensitiveAdminUnlocked(out string permErr))
                return (false, permErr);

            if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
                return (false, "ملف النسخة الاحتياطية المحدد غير موجود.");

            try
            {
                string firstChars = string.Empty;
                using (var sr = new StreamReader(sourceFilePath))
                {
                    char[] buf = new char[10];
                    int read = await sr.ReadAsync(buf, 0, buf.Length);
                    firstChars = new string(buf, 0, read).TrimStart();
                }

                // إذا كانت نسخة محمولة (.erpbackup) نتحقق من ختم الحماية الرقمي SHA-256 أولاً قبل أي إجراء على السيرفر
                PortableDatabaseSnapshot? preValidatedSnapshot = null;
                if (firstChars.StartsWith("{"))
                {
                    string rawJson = await File.ReadAllTextAsync(sourceFilePath, Encoding.UTF8);
                    preValidatedSnapshot = ValidateAndParseSignedSnapshot(rawJson);
                }

                string? preservedCustomRoot = null;
                try
                {
                    using var preConn = new SqlConnection(_connectionString);
                    await preConn.OpenAsync();
                    preservedCustomRoot = await preConn.ExecuteScalarAsync<string?>(
                        "SELECT SettingValue FROM dbo.SystemSettings WHERE SettingKey = @K",
                        new { K = SettingKeyServerRootDir });
                }
                catch { }

                // حفظ نسخة أمان (.bak) على قرص السيرفر نفسه قبل تنفيذ أي استعادة خارجية
                string? serverSafetyBakPath = await CreateServerPreRestoreSafetyBakAsync();
                string? autoSafetyBackupPath = await CreateAutoSafetyBackupBeforeRestoreAsync();

                string safetyNote = !string.IsNullOrWhiteSpace(serverSafetyBakPath)
                    ? $"\n\n🛡 تم حفظ نسخة أمان تلقائية للبيانات السابقة على قرص السيرفر مباشرة:\n{serverSafetyBakPath}"
                    : (!string.IsNullOrWhiteSpace(autoSafetyBackupPath)
                        ? $"\n\n🛡 تم حفظ نسخة أمان تلقائية لبياناتك السابقة في:\n{autoSafetyBackupPath}"
                        : string.Empty);

                if (preValidatedSnapshot != null)
                {
                    await ImportPortableSnapshotCoreAsync(preValidatedSnapshot, preservedCustomRoot);
                    return (true, $"تم التحقق من الختم الرقمي (SHA-256) واستعادة جميع بيانات النظام بنجاح!{safetyNote}");
                }

                var builder = new SqlConnectionStringBuilder(_connectionString);
                string dbName = string.IsNullOrWhiteSpace(builder.InitialCatalog) ? "SchoolEvaluationDB" : builder.InitialCatalog;

                var masterBuilder = new SqlConnectionStringBuilder(_connectionString)
                {
                    InitialCatalog = "master",
                    Pooling = false
                };

                SqlConnection.ClearAllPools();

                using var masterConn = new SqlConnection(masterBuilder.ConnectionString);
                await masterConn.OpenAsync();

                string restorePathToUse = sourceFilePath;
                string? tempCopiedPath = null;

                try
                {
                    try
                    {
                        await masterConn.QueryAsync("RESTORE HEADERONLY FROM DISK = @DiskPath", new { DiskPath = restorePathToUse });
                    }
                    catch
                    {
                        string? serverDefaultBackupDir = await masterConn.ExecuteScalarAsync<string?>(
                            "SELECT CONVERT(NVARCHAR(500), SERVERPROPERTY('InstanceDefaultBackupPath'))");

                        if (!string.IsNullOrWhiteSpace(serverDefaultBackupDir) && Directory.Exists(serverDefaultBackupDir))
                        {
                            tempCopiedPath = Path.Combine(serverDefaultBackupDir, $"{dbName}_RestoreTemp_{Guid.NewGuid():N}.bak");
                            File.Copy(sourceFilePath, tempCopiedPath, overwrite: true);
                            restorePathToUse = tempCopiedPath;
                        }
                    }

                    string restoreSql = $@"
                        IF DB_ID(N'{dbName}') IS NOT NULL
                        BEGIN
                            ALTER DATABASE [{dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                        END

                        RESTORE DATABASE [{dbName}]
                        FROM DISK = @DiskPath
                        WITH REPLACE;

                        ALTER DATABASE [{dbName}] SET MULTI_USER;";

                    await masterConn.ExecuteAsync(restoreSql, new { DiskPath = restorePathToUse }, commandTimeout: 240);
                }
                finally
                {
                    if (!string.IsNullOrWhiteSpace(tempCopiedPath) && File.Exists(tempCopiedPath))
                    {
                        try { File.Delete(tempCopiedPath); } catch { }
                    }

                    try
                    {
                        await masterConn.ExecuteAsync($@"
                            IF DB_ID(N'{dbName}') IS NOT NULL
                            BEGIN
                                ALTER DATABASE [{dbName}] SET MULTI_USER;
                            END");
                    }
                    catch { }
                }

                SqlConnection.ClearAllPools();

                using var checkConn = new SqlConnection(_connectionString);
                await DatabaseSchemaService.ForceReverifySchemaAsync(checkConn);
                if (!string.IsNullOrWhiteSpace(preservedCustomRoot))
                {
                    if (checkConn.State != ConnectionState.Open)
                        await checkConn.OpenAsync();
                    await UpsertSystemSettingAsync(checkConn, SettingKeyServerRootDir, preservedCustomRoot);
                }

                return (true, $"تمت استعادة قاعدة البيانات ({dbName}) بالكامل من النسخة الاحتياطية بنجاح!{safetyNote}");
            }
            catch (Exception ex)
            {
                return (false, $"حدث خطأ أثناء استعادة النسخة الاحتياطية:\n{ex.Message}");
            }
        }

        private async Task<string?> CreateAutoSafetyBackupBeforeRestoreAsync()
        {
            try
            {
                string autoBackupDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SchoolEvaluationERP_AutoBackups");
                Directory.CreateDirectory(autoBackupDir);

                string fileName = $"AutoSafetyBackup_{DateTime.Now:yyyyMMdd_HHmmss}.json";
                string fullPath = Path.Combine(autoBackupDir, fileName);

                await ExportPortableSnapshotAsync(fullPath);

                var oldFiles = new DirectoryInfo(autoBackupDir)
                    .GetFiles("AutoSafetyBackup_*.json")
                    .OrderByDescending(f => f.CreationTimeUtc)
                    .Skip(10)
                    .ToList();

                foreach (var oldFile in oldFiles)
                {
                    try { oldFile.Delete(); } catch { }
                }

                return fullPath;
            }
            catch
            {
                return null;
            }
        }

        private async Task ExportPortableSnapshotAsync(string filePath)
        {
            using var conn = new SqlConnection(_connectionString);
            await DatabaseSchemaService.EnsureSchemaV2Async(conn);
            if (conn.State != ConnectionState.Open)
                await conn.OpenAsync();

            var snapshot = new PortableDatabaseSnapshot
            {
                CreatedAt = DateTime.Now,
                CreatedBy = AuthService.CurrentSession?.FullName ?? "Admin",
                Users = await QueryTableAsDictionariesAsync(conn, "SELECT UserID, Username, PasswordHash, PasswordSalt, FullName, IsAdmin, MustChangePassword, IsActive, CreatedAt FROM dbo.Users"),
                UserPermissions = await QueryTableAsDictionariesAsync(conn, "SELECT PermissionID, UserID, ModuleCode, ModuleArabicName, CanRead, CanInsert, CanUpdate, CanDelete FROM dbo.UserPermissions"),
                Branches = await QueryTableAsDictionariesAsync(conn, "SELECT BranchID, BranchName, IsActive FROM dbo.Branches"),
                Categories = await QueryTableAsDictionariesAsync(conn, "SELECT CategoryID, DepartmentID, CategoryName, MaxIncentiveAmount, MinIncentiveAmount, IsActive FROM dbo.Categories"),
                MonthlyCategoryIncentives = await QueryTableAsDictionariesAsync(conn, "SELECT MonthlyIncentiveID, EvalYear, EvalMonth, CategoryID, MaxIncentiveAmount, MinIncentiveAmount, UpdatedAt FROM dbo.MonthlyCategoryIncentives"),
                Jobs = await QueryTableAsDictionariesAsync(conn, "SELECT JobID, CategoryID, JobTitle, IsActive FROM dbo.Jobs"),
                JobTypes = await QueryTableAsDictionariesAsync(conn, "SELECT JobTypeID, JobID, JobTypeName, IsActive FROM dbo.JobTypes"),
                EvaluatorGroups = await QueryTableAsDictionariesAsync(conn, "SELECT GroupID, GroupName, IsActive, IsSystemGroup, SystemGroupCode, MaxAllowedCount FROM dbo.EvaluatorGroups"),
                Evaluators = await QueryTableAsDictionariesAsync(conn, "SELECT EvaluatorID, GroupID, EvaluatorName, IsActive FROM dbo.Evaluators"),
                CategoryEvaluatorGroups = await QueryTableAsDictionariesAsync(conn, "SELECT CategoryEvaluatorGroupID, CategoryID, GroupID, WeightScore FROM dbo.CategoryEvaluatorGroups"),
                Employees = await QueryTableAsDictionariesAsync(conn, "SELECT EmployeeID, SystemName, EvaluationName, BranchID, DepartmentID, CategoryID, JobID, JobTypeID, HasIncentive, IsContinuing, IsActive, CreatedAt FROM dbo.Employees"),
                EmployeeEvaluators = await QueryTableAsDictionariesAsync(conn, "SELECT EmployeeEvaluatorID, EmployeeID, EvaluatorID FROM dbo.EmployeeEvaluators"),
                Templates = await QueryTableAsDictionariesAsync(conn, "SELECT TemplateID, TemplateGroupGuid, EvaluatorID, VersionNumber, IsCurrentVersion, IsDeleted, CreatedByUserID, CreatedAt FROM dbo.Templates"),
                TemplateSheets = await QueryTableAsDictionariesAsync(conn, "SELECT SheetID, TemplateID, SheetName, TargetCategoryID, TargetBranchID, TargetCategoryName, SortOrder FROM dbo.TemplateSheets"),
                SheetCriteria = await QueryTableAsDictionariesAsync(conn, "SELECT CriteriaID, SheetID, CriteriaTitle, MaxScore, ColumnOrder FROM dbo.SheetCriteria"),
                SheetEmployees = await QueryTableAsDictionariesAsync(conn, "SELECT SheetEmployeeID, SheetID, EmployeeID, RowOrder FROM dbo.SheetEmployees"),
                EvaluationRecords = await QueryTableAsDictionariesAsync(conn, "SELECT RecordID, TemplateID, EvaluatorID, EvalYear, EvalMonth, CreatedByUserID, CreatedAt, LastModifiedByUserID, LastModifiedAt, SnapshotEvaluatorName, SnapshotGroupName, SnapshotVersionNumber, SnapshotCreatedByFullName FROM dbo.EvaluationRecords"),
                EvaluationScores = await QueryTableAsDictionariesAsync(conn, "SELECT ScoreID, RecordID, SheetID, EmployeeID, CriteriaID, GivenScore, SnapshotEvaluatorWeight, SnapshotEvaluationName, SnapshotSystemName, SnapshotBranchName, SnapshotCategoryName, SnapshotJobTitle, SnapshotJobTypeName, SnapshotHasIncentive, SnapshotSheetName, SnapshotTargetCategoryName, SnapshotSheetSortOrder, SnapshotCriteriaTitle, SnapshotCriteriaMaxScore, SnapshotCriteriaOrder, RawEnteredCount FROM dbo.EvaluationScores"),
                EvaluationEmployeeAdjustments = await QueryTableAsDictionariesAsync(conn, "SELECT AdjustmentID, RecordID, SheetID, EmployeeID, BalancingDelta FROM dbo.EvaluationEmployeeAdjustments"),
                SystemTemplateExcludedEmployees = await QueryTableAsDictionariesAsync(conn, "SELECT ExcludedID, GroupID, EmployeeID FROM dbo.SystemTemplateExcludedEmployees"),
                MonthlyCategoryEvaluatorGroups = await QueryTableAsDictionariesAsync(conn, "SELECT MonthlyCatEvalGrpID, EvalYear, EvalMonth, CategoryID, GroupID, WeightScore, UpdatedAt FROM dbo.MonthlyCategoryEvaluatorGroups"),
                MonthlyEmployeeEvaluators = await QueryTableAsDictionariesAsync(conn, "SELECT MonthlyEmpEvalID, EvalYear, EvalMonth, EmployeeID, EvaluatorID, UpdatedAt FROM dbo.MonthlyEmployeeEvaluators"),
                MonthlyEmployeeSnapshots = await QueryTableAsDictionariesAsync(conn, "SELECT MonthlyEmpSnapID, EvalYear, EvalMonth, EmployeeID, CategoryID, HasIncentive, IsContinuing, UpdatedAt FROM dbo.MonthlyEmployeeSnapshots"),
                TemplateExcludedEmployees = await QueryTableAsDictionariesAsync(conn, "SELECT TemplateExcludedID, EvaluatorID, EmployeeID FROM dbo.TemplateExcludedEmployees"),
                TemplateVersionExcludedEmployees = await QueryTableAsDictionariesAsync(conn, "SELECT TemplateVerExcludedID, TemplateID, EmployeeID FROM dbo.TemplateVersionExcludedEmployees"),
                TemplateAssignedUsers = await QueryTableAsDictionariesAsync(conn, "SELECT TemplateAssignedUserID, EvaluatorID, UserID, AssignedAt FROM dbo.TemplateAssignedUsers"),
                MonthlyEvaluatorTemplates = await QueryTableAsDictionariesAsync(conn, "SELECT MonthlyEvalTemplateID, EvalYear, EvalMonth, EvaluatorID, TemplateID, UpdatedAt FROM dbo.MonthlyEvaluatorTemplates"),
                SystemSettings = await QueryTableAsDictionariesAsync(conn, "SELECT SettingKey, SettingValue, UpdatedAt FROM dbo.SystemSettings"),
                MonthlyClosedReports = await QueryTableAsDictionariesAsync(conn, "SELECT ClosedReportID, EvalYear, EvalMonth, IsLocked, LockedAt, LockedByUserName, SnapshotJson FROM dbo.MonthlyClosedReports")
            };

            string rawJson = JsonSerializer.Serialize(snapshot);
            var rootNode = JsonNode.Parse(rawJson)?.AsObject()
                ?? throw new InvalidOperationException("تعذر تجهيز بيانات النسخة الاحتياطية للتوقيع الرقمي.");

            rootNode.Remove(nameof(PortableDatabaseSnapshot.IntegritySignature));
            string canonicalPayload = rootNode.ToJsonString();
            string signature = ComputeSnapshotHmacHex(canonicalPayload);
            rootNode[nameof(PortableDatabaseSnapshot.IntegritySignature)] = signature;

            string signedJson = rootNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(filePath, signedJson, Encoding.UTF8);
        }

        private async Task ImportPortableSnapshotCoreAsync(PortableDatabaseSnapshot snapshot, string? preservedCustomRoot)
        {
            using var conn = new SqlConnection(_connectionString);
            await DatabaseSchemaService.EnsureSchemaV2Async(conn);
            if (conn.State != ConnectionState.Open)
                await conn.OpenAsync();

            using var tx = conn.BeginTransaction();
            try
            {
                await conn.ExecuteAsync(@"
                    DELETE FROM dbo.MonthlyClosedReports;
                    DELETE FROM dbo.SystemSettings;
                    DELETE FROM dbo.MonthlyEvaluatorTemplates;
                    DELETE FROM dbo.TemplateAssignedUsers;
                    DELETE FROM dbo.TemplateVersionExcludedEmployees;
                    DELETE FROM dbo.TemplateExcludedEmployees;
                    DELETE FROM dbo.MonthlyEmployeeSnapshots;
                    DELETE FROM dbo.MonthlyEmployeeEvaluators;
                    DELETE FROM dbo.MonthlyCategoryEvaluatorGroups;
                    DELETE FROM dbo.SystemTemplateExcludedEmployees;
                    DELETE FROM dbo.EvaluationEmployeeAdjustments;
                    DELETE FROM dbo.EvaluationScores;
                    DELETE FROM dbo.EvaluationRecords;
                    DELETE FROM dbo.SheetEmployees;
                    DELETE FROM dbo.SheetCriteria;
                    DELETE FROM dbo.TemplateSheets;
                    DELETE FROM dbo.Templates;
                    DELETE FROM dbo.EmployeeEvaluators;
                    DELETE FROM dbo.Employees;
                    DELETE FROM dbo.CategoryEvaluatorGroups;
                    DELETE FROM dbo.Evaluators;
                    DELETE FROM dbo.EvaluatorGroups;
                    DELETE FROM dbo.JobTypes;
                    DELETE FROM dbo.Jobs;
                    DELETE FROM dbo.MonthlyCategoryIncentives;
                    DELETE FROM dbo.Categories;
                    DELETE FROM dbo.Branches;
                    DELETE FROM dbo.UserPermissions;
                    DELETE FROM dbo.Users;", transaction: tx);

                await BulkInsertWithIdentityAsync(conn, tx, "dbo.Users", snapshot.Users);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.UserPermissions", snapshot.UserPermissions);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.Branches", snapshot.Branches);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.Categories", snapshot.Categories);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.MonthlyCategoryIncentives", snapshot.MonthlyCategoryIncentives);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.Jobs", snapshot.Jobs);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.JobTypes", snapshot.JobTypes);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.EvaluatorGroups", snapshot.EvaluatorGroups);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.Evaluators", snapshot.Evaluators);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.CategoryEvaluatorGroups", snapshot.CategoryEvaluatorGroups);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.Employees", snapshot.Employees);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.EmployeeEvaluators", snapshot.EmployeeEvaluators);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.Templates", snapshot.Templates);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.TemplateSheets", snapshot.TemplateSheets);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.SheetCriteria", snapshot.SheetCriteria);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.SheetEmployees", snapshot.SheetEmployees);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.EvaluationRecords", snapshot.EvaluationRecords);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.EvaluationScores", snapshot.EvaluationScores);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.EvaluationEmployeeAdjustments", snapshot.EvaluationEmployeeAdjustments);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.SystemTemplateExcludedEmployees", snapshot.SystemTemplateExcludedEmployees);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.MonthlyCategoryEvaluatorGroups", snapshot.MonthlyCategoryEvaluatorGroups);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.MonthlyEmployeeEvaluators", snapshot.MonthlyEmployeeEvaluators);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.MonthlyEmployeeSnapshots", snapshot.MonthlyEmployeeSnapshots);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.TemplateExcludedEmployees", snapshot.TemplateExcludedEmployees);
                if (snapshot.TemplateVersionExcludedEmployees != null && snapshot.TemplateVersionExcludedEmployees.Count > 0)
                {
                    await BulkInsertWithIdentityAsync(conn, tx, "dbo.TemplateVersionExcludedEmployees", snapshot.TemplateVersionExcludedEmployees);
                }
                else if (snapshot.TemplateExcludedEmployees != null && snapshot.TemplateExcludedEmployees.Count > 0)
                {
                    await conn.ExecuteAsync(@"
                        INSERT INTO dbo.TemplateVersionExcludedEmployees (TemplateID, EmployeeID)
                        SELECT DISTINCT t.TemplateID, tee.EmployeeID
                        FROM dbo.TemplateExcludedEmployees tee
                        INNER JOIN dbo.Templates t ON t.EvaluatorID = tee.EvaluatorID
                        WHERE t.IsDeleted = 0
                          AND NOT EXISTS (
                              SELECT 1
                              FROM dbo.SheetEmployees se
                              INNER JOIN dbo.TemplateSheets ts ON se.SheetID = ts.SheetID
                              WHERE ts.TemplateID = t.TemplateID AND se.EmployeeID = tee.EmployeeID
                          );", transaction: tx);
                }
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.TemplateAssignedUsers", snapshot.TemplateAssignedUsers);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.MonthlyEvaluatorTemplates", snapshot.MonthlyEvaluatorTemplates);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.SystemSettings", snapshot.SystemSettings);
                await BulkInsertWithIdentityAsync(conn, tx, "dbo.MonthlyClosedReports", snapshot.MonthlyClosedReports);

                if (!string.IsNullOrWhiteSpace(preservedCustomRoot))
                {
                    await UpsertSystemSettingAsync(conn, SettingKeyServerRootDir, preservedCustomRoot, tx);
                }

                await tx.CommitAsync();
            }
            catch
            {
                await tx.RollbackAsync();
                throw;
            }
        }

        private static async Task<List<Dictionary<string, object?>>> QueryTableAsDictionariesAsync(SqlConnection conn, string sql)
        {
            var result = new List<Dictionary<string, object?>>();
            using var cmd = new SqlCommand(sql, conn);
            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var row = new Dictionary<string, object?>();
                for (int i = 0; i < reader.FieldCount; i++)
                {
                    row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                }
                result.Add(row);
            }
            return result;
        }

        private static async Task BulkInsertWithIdentityAsync(
            SqlConnection conn,
            SqlTransaction tx,
            string tableName,
            List<Dictionary<string, object?>> rows)
        {
            if (rows == null || rows.Count == 0) return;

            var sqlColTypes = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
            using (var schemaCmd = new SqlCommand($"SELECT TOP 0 * FROM {tableName}", conn, tx))
            using (var schemaReader = await schemaCmd.ExecuteReaderAsync(CommandBehavior.SchemaOnly))
            {
                for (int i = 0; i < schemaReader.FieldCount; i++)
                {
                    sqlColTypes[schemaReader.GetName(i)] = schemaReader.GetFieldType(i);
                }
            }

            var dt = new DataTable();
            var activeCols = new List<(string ColName, Type TargetType)>();
            foreach (string colName in rows[0].Keys)
            {
                if (sqlColTypes.Count > 0 && !sqlColTypes.ContainsKey(colName))
                    continue;

                Type targetType = sqlColTypes.TryGetValue(colName, out var foundType) ? foundType : typeof(object);
                dt.Columns.Add(colName, targetType);
                activeCols.Add((colName, targetType));
            }

            foreach (var r in rows)
            {
                var dr = dt.NewRow();
                foreach (var (colName, targetType) in activeCols)
                {
                    if (!r.TryGetValue(colName, out var rawVal) || rawVal == null)
                    {
                        dr[colName] = DBNull.Value;
                        continue;
                    }

                    object? converted = rawVal is JsonElement je
                        ? ConvertJsonElement(je, targetType)
                        : ConvertRawValue(rawVal, targetType);

                    dr[colName] = converted ?? DBNull.Value;
                }
                dt.Rows.Add(dr);
            }

            using var bulk = new SqlBulkCopy(conn, SqlBulkCopyOptions.KeepIdentity | SqlBulkCopyOptions.KeepNulls, tx)
            {
                DestinationTableName = tableName,
                BulkCopyTimeout = 180
            };

            foreach (DataColumn col in dt.Columns)
            {
                bulk.ColumnMappings.Add(col.ColumnName, col.ColumnName);
            }

            await bulk.WriteToServerAsync(dt);
        }

        private static object? ConvertJsonElement(JsonElement je, Type targetType)
        {
            if (je.ValueKind == JsonValueKind.Null || je.ValueKind == JsonValueKind.Undefined)
                return null;

            if (targetType == typeof(Guid))
            {
                string? s = je.ValueKind == JsonValueKind.String ? je.GetString() : je.ToString();
                return Guid.TryParse(s, out Guid g) ? g : null;
            }

            if (targetType == typeof(DateTime))
            {
                if (je.ValueKind == JsonValueKind.String && je.TryGetDateTime(out DateTime dt))
                    return dt;
                string? s = je.ValueKind == JsonValueKind.String ? je.GetString() : je.ToString();
                return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime parsedDt)
                    ? parsedDt
                    : (DateTime.TryParse(s, out DateTime fallbackDt) ? fallbackDt : null);
            }

            if (targetType == typeof(bool))
            {
                return je.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Number => je.TryGetInt64(out long n) && n != 0,
                    JsonValueKind.String => bool.TryParse(je.GetString(), out bool b)
                        ? b
                        : (je.GetString() == "1"),
                    _ => false
                };
            }

            if (targetType == typeof(int))
                return je.ValueKind == JsonValueKind.Number ? je.GetInt32() : (int.TryParse(je.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out int v) ? v : null);

            if (targetType == typeof(long))
                return je.ValueKind == JsonValueKind.Number ? je.GetInt64() : (long.TryParse(je.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out long v) ? v : null);

            if (targetType == typeof(short))
                return je.ValueKind == JsonValueKind.Number ? je.GetInt16() : (short.TryParse(je.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out short v) ? v : null);

            if (targetType == typeof(byte))
                return je.ValueKind == JsonValueKind.Number ? je.GetByte() : (byte.TryParse(je.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out byte v) ? v : null);

            if (targetType == typeof(decimal))
                return je.ValueKind == JsonValueKind.Number ? je.GetDecimal() : (decimal.TryParse(je.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal v) ? v : null);

            if (targetType == typeof(double))
                return je.ValueKind == JsonValueKind.Number ? je.GetDouble() : (double.TryParse(je.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out double v) ? v : null);

            if (targetType == typeof(string))
                return je.ValueKind == JsonValueKind.String ? je.GetString() : je.ToString();

            return je.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number => je.TryGetInt64(out long l) ? l : je.GetDecimal(),
                JsonValueKind.String => je.GetString(),
                _ => je.ToString()
            };
        }

        private static object? ConvertRawValue(object value, Type targetType)
        {
            if (targetType == typeof(object) || targetType.IsInstanceOfType(value))
                return value;

            if (targetType == typeof(Guid))
                return Guid.TryParse(value.ToString(), out Guid g) ? g : null;

            if (targetType == typeof(DateTime))
                return DateTime.TryParse(value.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime dt) ? dt : null;

            return Convert.ChangeType(value, targetType, CultureInfo.InvariantCulture);
        }
    }
}


















