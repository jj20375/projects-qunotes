using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuotePlatform.Api.Modules.Common;

namespace QuotePlatform.Api.Modules.Quotes;

/// <summary>
/// 報價單客戶免登入分享連結管理控制器（需登入且遵循報價與專案資料範圍）。
/// </summary>
/// <param name="service">報價分享與公開門戶服務。</param>
[Route("api/quotes/{quoteId:guid}/share-links")]
public sealed class QuoteShareLinksController(QuoteShareService service) : ScopedControllerBase
{
    /// <summary>
    /// 列出指定報價單之所有客戶分享連結紀錄、檢視次數與簽回存證。
    /// </summary>
    /// <param name="quoteId">報價單唯一識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>連結管理列表回應。</returns>
    [HttpGet]
    public async Task<ActionResult> List(Guid quoteId, CancellationToken cancellationToken) =>
        TryCompany("quotes", "read", out var scope)
            ? ToResult(await service.ListAsync(scope, quoteId, cancellationToken))
            : Forbidden();

    /// <summary>
    /// 為指定報價單建立一條新的客戶免登入分享連結（一次性回傳明文權杖）。
    /// </summary>
    /// <param name="quoteId">報價單唯一識別碼。</param>
    /// <param name="request">連結有效天數、選填驗證碼與線上簽回設定。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>建立完成之連結摘要與權杖。</returns>
    [HttpPost]
    public async Task<ActionResult> Create(Guid quoteId, [FromBody] CreateQuoteShareLinkRequest? request, CancellationToken cancellationToken) =>
        TryCompany("quotes", "update", out var scope)
            ? ToResult(await service.CreateAsync(scope, quoteId, request ?? new CreateQuoteShareLinkRequest(null, null, null, null), cancellationToken))
            : Forbidden();

    /// <summary>
    /// 立即撤銷指定之報價分享連結。
    /// </summary>
    /// <param name="quoteId">報價單唯一識別碼。</param>
    /// <param name="linkId">分享連結唯一識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>成功回傳 204 NoContent。</returns>
    [HttpPost("{linkId:guid}/revoke")]
    public async Task<ActionResult> Revoke(Guid quoteId, Guid linkId, CancellationToken cancellationToken) =>
        TryCompany("quotes", "update", out var scope)
            ? ToResult(await service.RevokeAsync(scope, quoteId, linkId, cancellationToken))
            : Forbidden();
}

/// <summary>
/// 客戶免登入線上報價檢視與簽回公開控制器（不需 JWT，憑高強度權杖與選填驗證碼存取，嚴格不含內部成本欄位）。
/// </summary>
/// <param name="service">報價分享與公開門戶服務。</param>
[ApiController]
[AllowAnonymous]
[Route("api/public/quotes")]
public sealed class PublicQuotePortalController(QuoteShareService service) : ControllerBase
{
    /// <summary>
    /// 憑分享權杖（與選填驗證碼）取得公開報價單檢視內容並累加檢視次數。
    /// </summary>
    /// <param name="request">分享權杖與驗證碼請求本文。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>公開報價單資料或驗證碼提示。</returns>
    [HttpPost("view")]
    public async Task<ActionResult> View([FromBody] PublicQuoteAccessRequest request, CancellationToken cancellationToken) =>
        ToResult(await service.PublicViewAsync(request, HttpContext.Connection.RemoteIpAddress?.ToString(), cancellationToken));

    /// <summary>
    /// 憑分享權杖（與選填驗證碼）下載官方報價單 PDF 檔案。
    /// </summary>
    /// <param name="request">分享權杖與驗證碼請求本文。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>PDF 檔案二進位串流或錯誤狀態。</returns>
    [HttpPost("pdf")]
    public async Task<ActionResult> Pdf([FromBody] PublicQuoteAccessRequest request, CancellationToken cancellationToken)
    {
        var result = await service.PublicPdfAsync(request, HttpContext.Connection.RemoteIpAddress?.ToString(), cancellationToken);
        if (result.Status != StatusCodes.Status200OK)
            return StatusCode(result.Status, new { message = result.Message });
        return File(result.Value.Bytes, "application/pdf", result.Value.FileName);
    }

    /// <summary>
    /// 提交客戶線上簽回接受或婉拒回饋（含簽核人資訊與手寫簽名存證）。
    /// </summary>
    /// <param name="request">簽核回覆請求本文。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>簽核完成後之憑證摘要。</returns>
    [HttpPost("respond")]
    public async Task<ActionResult> Respond([FromBody] PublicQuoteRespondRequest request, CancellationToken cancellationToken) =>
        ToResult(await service.PublicRespondAsync(request, HttpContext.Connection.RemoteIpAddress?.ToString(), cancellationToken));

    private ActionResult ToResult<T>(ServiceResult<T> result) => result.Status switch
    {
        StatusCodes.Status200OK => Ok(result.Value),
        StatusCodes.Status201Created => StatusCode(StatusCodes.Status201Created, result.Value),
        _ => StatusCode(result.Status, new { message = result.Message }),
    };
}
