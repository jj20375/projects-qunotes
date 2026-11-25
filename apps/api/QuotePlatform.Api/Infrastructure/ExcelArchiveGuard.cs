using System.IO.Compression;

namespace QuotePlatform.Api.Infrastructure;

/// <summary>
/// Office Open XML（.xlsx）壓縮結構安全檢查，防範高壓縮比解壓縮炸彈（Zip Bomb）耗盡容器記憶體。
/// </summary>
public static class ExcelArchiveGuard
{
    /// <summary>單一 .xlsx 壓縮包內允許的最大項目數量。</summary>
    public const int MaxEntries = 1_000;

    /// <summary>單一壓縮項目允許的最大解壓縮大小（35 MB）。</summary>
    public const long MaxSingleEntryBytes = 35L * 1024 * 1024;

    /// <summary>整個 .xlsx 壓縮包允許的最大解壓縮總大小（60 MB）。</summary>
    public const long MaxTotalUncompressedBytes = 60L * 1024 * 1024;

    /// <summary>
    /// 在交由 ClosedXML 載入前先檢查可定位串流之 ZIP 結構與解壓後總大小；檢查通過後自動將串流位置歸零。
    /// </summary>
    /// <param name="stream">可搜尋（CanSeek）之 .xlsx 串流。</param>
    /// <exception cref="InvalidDataException">非合法 ZIP、項目數過多或解壓縮體積超過安全上限時拋出。</exception>
    public static void EnsureSafeXlsx(Stream stream)
    {
        stream.Position = 0;
        try
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            if (archive.Entries.Count == 0 || archive.Entries.Count > MaxEntries)
                throw new InvalidDataException("Excel 檔案內部結構異常或工作表項目過多。");

            long totalBytes = 0;
            foreach (var entry in archive.Entries)
            {
                if (entry.Length < 0 || entry.Length > MaxSingleEntryBytes)
                    throw new InvalidDataException("Excel 檔案解壓縮內容超過安全上限，無法匯入。");
                totalBytes += entry.Length;
                if (totalBytes > MaxTotalUncompressedBytes)
                    throw new InvalidDataException("Excel 檔案解壓縮總大小超過安全上限（60 MB），無法匯入。");
            }
        }
        catch (InvalidDataException exception) when (!exception.Message.StartsWith("Excel ", StringComparison.Ordinal))
        {
            throw new InvalidDataException("無法讀取 Excel 檔案，請確認格式是否為合法的 .xlsx。");
        }
        finally
        {
            if (stream.CanSeek) stream.Position = 0;
        }
    }

    /// <summary>供 <c>--self-test</c> 驗證正常壓縮包放行與異常非 ZIP 攔截。</summary>
    public static void AssertExamples()
    {
        using var okStream = new MemoryStream();
        using (var zip = new ZipArchive(okStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry("[Content_Types].xml");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("<Types/>");
        }
        EnsureSafeXlsx(okStream);
        if (okStream.Position != 0) throw new InvalidOperationException("ExcelArchiveGuard 未將串流位置歸零。");

        using var badStream = new MemoryStream([1, 2, 3, 4]);
        var threw = false;
        try
        {
            EnsureSafeXlsx(badStream);
        }
        catch (InvalidDataException)
        {
            threw = true;
        }
        if (!threw) throw new InvalidOperationException("ExcelArchiveGuard 應拒絕非 ZIP 串流。");
    }
}
