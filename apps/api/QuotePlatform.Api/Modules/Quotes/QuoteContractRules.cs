using Microsoft.EntityFrameworkCore;
using QuotePlatform.Api.Infrastructure;

namespace QuotePlatform.Api.Modules.Quotes;

/// <summary>
/// 專案報價單金額規則：一個專案可以同時有多份客戶已接受（定案）的報價單，
/// 專案的報價單金額（ContractAmount）為所有已接受報價單的合計。
/// </summary>
public static class QuoteContractRules
{
    /// <summary>
    /// 客戶接受報價單後，重算並回寫專案的報價單金額（未稅與含稅）。
    /// </summary>
    /// <param name="db">資料庫內容。</param>
    /// <param name="project">要回寫的專案（需為追蹤中實體）。</param>
    /// <param name="acceptedNow">剛被接受、尚未存檔的報價單。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>非同步工作。</returns>
    public static async Task ApplyAcceptedTotalsAsync(QuoteDbContext db, Project project, Quote acceptedNow, CancellationToken cancellationToken)
    {
        // acceptedNow 的狀態還沒存進資料庫，查詢不會包含它；必須排除自己再另外加上，才不會漏算也不會重複算。
        var others = await db.Quotes.AsNoTracking()
            .Where(value => value.ProjectId == project.Id && value.Id != acceptedNow.Id && value.Status == QuoteStatuses.Accepted)
            .Select(value => new { value.NetAmount, value.Total })
            .ToListAsync(cancellationToken);
        project.ContractAmount = others.Sum(value => value.NetAmount) + acceptedNow.NetAmount;
        project.ContractTotal = others.Sum(value => value.Total) + acceptedNow.Total;
    }
}
