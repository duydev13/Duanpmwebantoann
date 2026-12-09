using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace CafeWeb.Services;

public record BackupFileInfo(
    string FileName,
    long SizeBytes,
    DateTime CreatedAtUtc,
    string Sha256Checksum,
    bool HasChecksumFile);

/// <summary>
/// Dịch vụ sao lưu cơ sở dữ liệu SQLite trực tuyến (Online Backup API) kèm mã kiểm tra toàn vẹn SHA-256.
/// </summary>
public class DatabaseBackupService
{
    private readonly string _dbPath;
    private readonly string _backupDir;
    private readonly SecurityAuditService _auditService;

    public DatabaseBackupService(
        IConfiguration configuration,
        IWebHostEnvironment env,
        SecurityAuditService auditService)
    {
        _auditService = auditService;
        var connStr = configuration.GetConnectionString("DefaultConnection") ?? "Data Source=cafeweb.db";
        var csBuilder = new SqliteConnectionStringBuilder(connStr);
        var dataSource = csBuilder.DataSource;
        _dbPath = Path.IsPathRooted(dataSource)
            ? dataSource
            : Path.Combine(env.ContentRootPath, dataSource);

        _backupDir = Path.Combine(env.ContentRootPath, "backups");
        Directory.CreateDirectory(_backupDir);
    }

    public string BackupDirectory => _backupDir;

    public async Task<BackupFileInfo> CreateBackupAsync(HttpContext? httpContext = null, int maxRetainedBackups = 30)
    {
        var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
        var tempDbFile = Path.Combine(_backupDir, $"cafeweb_backup_{timestamp}.db");
        var zipFileName = $"cafeweb_backup_{timestamp}.zip";
        var zipFilePath = Path.Combine(_backupDir, zipFileName);
        var shaFilePath = zipFilePath + ".sha256";

        // Sử dụng SQLite Online Backup API (an toàn tuyệt đối ngay cả khi DB đang ghi WAL)
        await using (var source = new SqliteConnection($"Data Source={_dbPath}"))
        await using (var destination = new SqliteConnection($"Data Source={tempDbFile}"))
        {
            await source.OpenAsync();
            await destination.OpenAsync();
            source.BackupDatabase(destination);
        }

        // Kiểm tra tính toàn vẹn của bản sao lưu trước khi nén
        var integrityOk = await VerifySqliteFileIntegrityAsync(tempDbFile);
        if (!integrityOk)
        {
            File.Delete(tempDbFile);
            throw new InvalidOperationException("Kiểm tra toàn vẹn PRAGMA integrity_check thất bại trên bản sao lưu.");
        }

        using (var archive = ZipFile.Open(zipFilePath, ZipArchiveMode.Create))
        {
            archive.CreateEntryFromFile(tempDbFile, "cafeweb.db", CompressionLevel.Optimal);
        }

        File.Delete(tempDbFile);

        var sha256 = await ComputeSha256Async(zipFilePath);
        await File.WriteAllTextAsync(shaFilePath, $"{sha256}  {zipFileName}{Environment.NewLine}");

        EnforceRetentionPolicy(maxRetainedBackups);

        var fi = new FileInfo(zipFilePath);
        await _auditService.LogAsync(
            httpContext,
            "DATABASE_BACKUP_CREATED",
            "Info",
            $"Đã tạo bản sao lưu {zipFileName} ({fi.Length:N0} bytes), SHA-256: {sha256[..16]}...");

        return new BackupFileInfo(zipFileName, fi.Length, fi.CreationTimeUtc, sha256, true);
    }

    public List<BackupFileInfo> ListBackups()
    {
        if (!Directory.Exists(_backupDir))
        {
            return new List<BackupFileInfo>();
        }

        var files = Directory.GetFiles(_backupDir, "cafeweb_backup_*.zip")
            .Select(path => new FileInfo(path))
            .OrderByDescending(f => f.CreationTimeUtc)
            .ToList();

        var result = new List<BackupFileInfo>(files.Count);
        foreach (var f in files)
        {
            var shaPath = f.FullName + ".sha256";
            var hasSha = File.Exists(shaPath);
            var checksum = hasSha
                ? File.ReadAllText(shaPath).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty
                : string.Empty;

            result.Add(new BackupFileInfo(f.Name, f.Length, f.CreationTimeUtc, checksum, hasSha));
        }

        return result;
    }

    public async Task<(bool IsValid, string Message)> VerifyBackupArchiveAsync(string fileName, HttpContext? httpContext = null)
    {
        var safeName = Path.GetFileName(fileName);
        if (!safeName.StartsWith("cafeweb_backup_", StringComparison.Ordinal) || !safeName.EndsWith(".zip", StringComparison.Ordinal))
        {
            return (false, "Tên tệp sao lưu không hợp lệ.");
        }

        var zipPath = Path.Combine(_backupDir, safeName);
        if (!File.Exists(zipPath))
        {
            return (false, "Không tìm thấy tệp sao lưu.");
        }

        var shaPath = zipPath + ".sha256";
        var currentSha = await ComputeSha256Async(zipPath);
        if (File.Exists(shaPath))
        {
            var expectedSha = File.ReadAllText(shaPath).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
            if (!string.Equals(currentSha, expectedSha, StringComparison.OrdinalIgnoreCase))
            {
                await _auditService.LogAsync(httpContext, "BACKUP_INTEGRITY_FAILED", "Critical", $"Mã băm SHA-256 của {safeName} không khớp!");
                return (false, "Cảnh báo: Mã băm SHA-256 không khớp — tệp sao lưu có thể đã bị chỉnh sửa hoặc hỏng!");
            }
        }

        var tempExtract = Path.Combine(_backupDir, $"verify_{Guid.NewGuid():N}.db");
        try
        {
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                var entry = archive.GetEntry("cafeweb.db");
                if (entry is null)
                {
                    return (false, "Tệp nén không chứa cơ sở dữ liệu cafeweb.db.");
                }

                entry.ExtractToFile(tempExtract, overwrite: true);
            }

            var ok = await VerifySqliteFileIntegrityAsync(tempExtract);
            await _auditService.LogAsync(
                httpContext,
                "BACKUP_VERIFIED",
                ok ? "Info" : "Critical",
                $"Kiểm tra phục hồi thử bản sao lưu {safeName}: {(ok ? "Hợp lệ (PRAGMA integrity_check = ok)" : "Lỗi toàn vẹn")}.");

            return ok
                ? (true, $"Bản sao lưu {safeName} toàn vẹn 100% (SHA-256 khớp & PRAGMA integrity_check = ok).")
                : (false, "Cơ sở dữ liệu trong bản sao lưu bị lỗi cấu trúc.");
        }
        finally
        {
            if (File.Exists(tempExtract))
            {
                File.Delete(tempExtract);
            }
        }
    }

    private static async Task<bool> VerifySqliteFileIntegrityAsync(string sqlitePath)
    {
        await using var conn = new SqliteConnection($"Data Source={sqlitePath};Mode=ReadOnly");
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA integrity_check;";
        var result = (await cmd.ExecuteScalarAsync())?.ToString();
        return string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string> ComputeSha256Async(string filePath)
    {
        await using var stream = File.OpenRead(filePath);
        var hash = await SHA256.HashDataAsync(stream);
        return Convert.ToHexStringLower(hash);
    }

    private void EnforceRetentionPolicy(int maxCount)
    {
        var oldFiles = Directory.GetFiles(_backupDir, "cafeweb_backup_*.zip")
            .Select(p => new FileInfo(p))
            .OrderByDescending(f => f.CreationTimeUtc)
            .Skip(maxCount)
            .ToList();

        foreach (var file in oldFiles)
        {
            file.Delete();
            var sha = file.FullName + ".sha256";
            if (File.Exists(sha))
            {
                File.Delete(sha);
            }
        }
    }
}
