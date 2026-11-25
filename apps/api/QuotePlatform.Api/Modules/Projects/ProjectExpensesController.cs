using Microsoft.AspNetCore.Mvc;
using QuotePlatform.Api.Modules.Common;

namespace QuotePlatform.Api.Modules.Projects;

/// <summary>
/// 專案實際損益與成本支出控制器（需具專案權限且開放 <c>quotes:view_cost</c> 成本檢視子功能）。
/// </summary>
/// <param name="service">專案成本支出與損益計算服務。</param>
[Route("api/projects/{projectId:guid}")]
public sealed class ProjectExpensesController(ProjectExpenseService service) : ScopedControllerBase
{
    /// <summary>
    /// 取得專案預估毛利 vs. 實際毛利彙總、各類別成本分布與分頁支出明細。
    /// </summary>
    /// <param name="projectId">專案唯一識別碼。</param>
    /// <param name="query">支出類別、關鍵字、排序與分頁條件。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>專案損益與支出明細回應。</returns>
    [HttpGet("profit")]
    public async Task<ActionResult> GetProfit(Guid projectId, [FromQuery] ProjectExpenseQuery query, CancellationToken cancellationToken)
    {
        if (!TryCompany("projects", "read", out var scope) || !scope.HasOption("quotes", "view_cost"))
            return Forbidden("需要成本與毛利檢視權限才能存取專案損益。");
        return ToResult(await service.GetProfitAsync(scope, projectId, query, cancellationToken));
    }

    /// <summary>
    /// 新增一筆專案實際成本支出紀錄。
    /// </summary>
    /// <param name="projectId">專案唯一識別碼。</param>
    /// <param name="input">支出表單資料。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>建立完成之支出 ID 與含稅合計。</returns>
    [HttpPost("expenses")]
    public async Task<ActionResult> Create(Guid projectId, ProjectExpenseInput input, CancellationToken cancellationToken)
    {
        if (!TryCompany("projects", "update", out var scope) || !scope.HasOption("quotes", "view_cost"))
            return Forbidden("需要專案修改與成本檢視權限才能新增成本支出。");
        return ToResult(await service.CreateAsync(scope, projectId, input, cancellationToken));
    }

    /// <summary>
    /// 更新指定專案成本支出紀錄。
    /// </summary>
    /// <param name="projectId">專案唯一識別碼。</param>
    /// <param name="expenseId">支出紀錄唯一識別碼。</param>
    /// <param name="input">更新後的支出表單資料。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>成功回傳 204 NoContent。</returns>
    [HttpPut("expenses/{expenseId:guid}")]
    public async Task<ActionResult> Update(Guid projectId, Guid expenseId, ProjectExpenseInput input, CancellationToken cancellationToken)
    {
        if (!TryCompany("projects", "update", out var scope) || !scope.HasOption("quotes", "view_cost"))
            return Forbidden("需要專案修改與成本檢視權限才能修改成本支出。");
        return ToResult(await service.UpdateAsync(scope, projectId, expenseId, input, cancellationToken));
    }

    /// <summary>
    /// 軟刪除指定專案成本支出紀錄。
    /// </summary>
    /// <param name="projectId">專案唯一識別碼。</param>
    /// <param name="expenseId">支出紀錄唯一識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>成功回傳 204 NoContent。</returns>
    [HttpDelete("expenses/{expenseId:guid}")]
    public async Task<ActionResult> Delete(Guid projectId, Guid expenseId, CancellationToken cancellationToken)
    {
        if (!TryCompany("projects", "update", out var scope) || !scope.HasOption("quotes", "view_cost"))
            return Forbidden("需要專案修改與成本檢視權限才能刪除成本支出。");
        return ToResult(await service.DeleteAsync(scope, projectId, expenseId, cancellationToken));
    }
}
