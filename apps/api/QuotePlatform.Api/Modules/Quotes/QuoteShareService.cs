using Microsoft.EntityFrameworkCore;
using QuotePlatform.Api.Infrastructure;
using QuotePlatform.Api.Modules.Common;
using QuotePlatform.Api.Modules.Office;

namespace QuotePlatform.Api.Modules.Quotes;

/// <summary>
/// 建立報價單客戶免登入分享連結的請求契約。
/// </summary>
/// <param name="ExpireDays">有效天數（1–90 天，預設 14 天）。</param>
/// <param name="Pin">選填存取驗證碼（4–12 碼英數字）。</param>
/// <param name="AllowRespond">是否允許客戶線上簽回或婉拒（預設 true）。</param>
/// <param name="MarkAsSent">當報價目前為已核准（approved）時，是否順帶標記為已送出（sent）。</param>
public sealed record CreateQuoteShareLinkRequest(int? ExpireDays, string? Pin, bool? AllowRespond, bool? MarkAsSent);

/// <summary>
/// 公開端點檢視或下載報價單之請求契約（權杖置於 Body 避免寫入 URL 存取日誌）。
/// </summary>
/// <param name="Token">分享連結權杖明文。</param>
/// <param name="Pin">選填存取驗證碼。</param>
public sealed record PublicQuoteAccessRequest(string? Token, string? Pin);

/// <summary>
/// 客戶於公開門戶提交線上簽回接受或婉拒之請求契約。
/// </summary>
/// <param name="Token">分享連結權杖明文。</param>
/// <param name="Pin">選填存取驗證碼。</param>
/// <param name="Action">回覆動作：<c>accept</c>（簽回接受）或 <c>reject</c>（婉拒）。</param>
/// <param name="ResponderName">簽核人姓名（必填）。</param>
/// <param name="ResponderTitle">簽核人職稱或部門（選填）。</param>
/// <param name="Note">簽回備註或婉拒原因（婉拒時必填）。</param>
/// <param name="SignatureDataUrl">選填手寫簽名 PNG Data URL。</param>
public sealed record PublicQuoteRespondRequest(
    string? Token,
    string? Pin,
    string? Action,
    string? ResponderName,
    string? ResponderTitle,
    string? Note,
    string? SignatureDataUrl);

/// <summary>
/// 報價單客戶免登入檢視與線上簽回服務。
/// 公開端點嚴格排除所有內部成本與毛利欄位，並於驗證權杖後立即將 <see cref="CompanyContext"/> 鎖定至對應公司。
/// </summary>
/// <param name="db">資料庫上下文。</param>
/// <param name="companyContext">公司範圍上下文（供公開端點鎖定公司隔離用）。</param>
/// <param name="quotes">報價核心服務（供內部管理端點檢查資料範圍用）。</param>
/// <param name="logos">公司 Logo 快取服務。</param>
/// <param name="audit">稽核紀錄服務。</param>
/// <param name="rateGate">執行緒安全滑動時間窗限流器。</param>
public sealed class QuoteShareService(
    QuoteDbContext db,
    CompanyContext companyContext,
    QuoteService quotes,
    CompanyLogoService logos,
    AuditService audit,
    RateGate rateGate)
{
    private static readonly string[] ShareableStatuses = [QuoteStatuses.Approved, QuoteStatuses.Sent, QuoteStatuses.Accepted, QuoteStatuses.Rejected];
    private static readonly string[] OpenQuoteStatuses = [QuoteStatuses.Draft, QuoteStatuses.PendingApproval, QuoteStatuses.Approved, QuoteStatuses.Sent];
    private const int PublicRateLimitPerMinute = 40;
    private const int PinAttemptLimitPerIp15Min = 10;
    private const int PinAttemptLimitPerLink15Min = 25;

    /// <summary>
    /// 列出指定報價單已建立的所有客戶分享連結紀錄（含開啟次數、最後開啟時間與簽回存證）。
    /// </summary>
    /// <param name="scope">當前已驗證請求範圍。</param>
    /// <param name="quoteId">報價單唯一識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>連結管理清單與是否可新增連結旗標。</returns>
    public async Task<ServiceResult<object>> ListAsync(RequestScope scope, Guid quoteId, CancellationToken cancellationToken)
    {
        var context = await quotes.LoadAsync(scope, quoteId, track: false, cancellationToken);
        if (context is null) return ServiceResult<object>.NotFound("找不到報價單。");

        var rows = await db.QuoteShareLinks.AsNoTracking()
            .Where(value => value.QuoteId == quoteId)
            .OrderByDescending(value => value.CreatedAt)
            .ToListAsync(cancellationToken);

        var creatorIds = rows.Select(value => value.CreatedBy).Distinct().ToList();
        var creators = creatorIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Users.AsNoTracking()
                .Where(value => creatorIds.Contains(value.Id))
                .ToDictionaryAsync(value => value.Id, value => value.DisplayName, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var canCreate = context.CanWrite && context.Quote.IsLatest && context.Quote.Status is QuoteStatuses.Approved or QuoteStatuses.Sent;
        return ServiceResult<object>.Ok(new
        {
            quoteStatus = context.Quote.Status,
            canCreate,
            canRevoke = context.CanWrite,
            items = rows.Select(link => new
            {
                link.Id,
                link.TokenPrefix,
                hasPin = link.PinHash is not null,
                link.AllowRespond,
                link.ExpiresAt,
                link.RevokedAt,
                status = ResolveLinkStatus(link, now),
                link.ViewCount,
                link.FirstViewedAt,
                link.LastViewedAt,
                link.LastViewedIp,
                link.RespondedAction,
                link.RespondedAt,
                link.ResponderName,
                link.ResponderTitle,
                link.ResponderNote,
                link.ResponderIp,
                link.SignatureDataUrl,
                createdByName = creators.GetValueOrDefault(link.CreatedBy, "系統"),
                link.CreatedAt,
            }),
        });
    }

    /// <summary>
    /// 為指定報價單建立一條新的客戶免登入分享連結，並一次性回傳原始權杖。
    /// </summary>
    /// <param name="scope">當前已驗證請求範圍。</param>
    /// <param name="quoteId">報價單唯一識別碼。</param>
    /// <param name="request">連結有效天數、選填驗證碼與簽回設定。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>新建立連結摘要與一次性明文 <c>token</c>。</returns>
    public async Task<ServiceResult<object>> CreateAsync(
        RequestScope scope,
        Guid quoteId,
        CreateQuoteShareLinkRequest request,
        CancellationToken cancellationToken)
    {
        var context = await quotes.LoadAsync(scope, quoteId, track: true, cancellationToken);
        if (context is null) return ServiceResult<object>.NotFound("找不到報價單。");
        if (!context.CanWrite) return ServiceResult<object>.Forbidden("您對此專案只有檢視權限，無法建立客戶連結。");

        var quote = context.Quote;
        if (!quote.IsLatest) return ServiceResult<object>.BadRequest("只有最新版本的報價單才能建立分享連結。");
        if (quote.Status is not (QuoteStatuses.Approved or QuoteStatuses.Sent))
            return ServiceResult<object>.BadRequest("只有已核准或已送出的報價單才能產生客戶分享連結。");

        var expireDays = request.ExpireDays ?? QuoteShareRules.DefaultExpireDays;
        if (expireDays < 1 || expireDays > QuoteShareRules.MaxExpireDays)
            return ServiceResult<object>.BadRequest($"連結有效天數必須介於 1 至 {QuoteShareRules.MaxExpireDays} 天。");
        if (QuoteShareRules.ValidatePin(request.Pin) is string pinError)
            return ServiceResult<object>.BadRequest(pinError);

        var (token, tokenHash, tokenPrefix) = QuoteShareRules.CreateToken();
        var now = DateTimeOffset.UtcNow;
        var hasPin = !string.IsNullOrWhiteSpace(request.Pin);
        var link = new QuoteShareLink
        {
            QuoteId = quote.Id,
            TokenHash = tokenHash,
            TokenPrefix = tokenPrefix,
            PinHash = hasPin ? QuoteShareRules.HashPin(request.Pin!) : null,
            AllowRespond = request.AllowRespond ?? true,
            ExpiresAt = now.AddDays(expireDays),
            CreatedBy = scope.UserId,
            CreatedAt = now,
        };

        var autoMarkedSent = false;
        if (quote.Status == QuoteStatuses.Approved && (request.MarkAsSent ?? true))
        {
            quote.Status = QuoteStatuses.Sent;
            quote.SentAt = now;
            quote.UpdatedBy = scope.UserId;
            quote.UpdatedAt = now;
            autoMarkedSent = true;
            audit.Add(scope.CompanyId, scope.UserId, "quote", quote.Id, "send",
                after: new { from = QuoteStatuses.Approved, to = QuoteStatuses.Sent, reason = "產生客戶線上報價連結" });
        }

        db.QuoteShareLinks.Add(link);
        audit.Add(scope.CompanyId, scope.UserId, "quote_share_link", link.Id, "create",
            after: new { quote.Id, quote.QuoteNo, quote.RevisionNo, link.TokenPrefix, hasPin, link.AllowRespond, link.ExpiresAt });
        await db.SaveChangesAsync(cancellationToken);

        return ServiceResult<object>.Created(new
        {
            link.Id,
            token,
            path = $"/q?t={token}",
            link.TokenPrefix,
            hasPin,
            link.AllowRespond,
            link.ExpiresAt,
            autoMarkedSent,
        });
    }

    /// <summary>
    /// 立即撤銷指定報價分享連結，撤銷後客戶即無法存取。
    /// </summary>
    /// <param name="scope">當前已驗證請求範圍。</param>
    /// <param name="quoteId">報價單唯一識別碼。</param>
    /// <param name="linkId">分享連結唯一識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>成功回傳 204 NoContent。</returns>
    public async Task<ServiceResult<Empty>> RevokeAsync(RequestScope scope, Guid quoteId, Guid linkId, CancellationToken cancellationToken)
    {
        var context = await quotes.LoadAsync(scope, quoteId, track: false, cancellationToken);
        if (context is null) return ServiceResult<Empty>.NotFound("找不到報價單。");
        if (!context.CanWrite) return ServiceResult<Empty>.Forbidden("沒有撤銷此分享連結的權限。");

        var link = await db.QuoteShareLinks.SingleOrDefaultAsync(value => value.Id == linkId && value.QuoteId == quoteId, cancellationToken);
        if (link is null) return ServiceResult<Empty>.NotFound("找不到分享連結。");
        if (link.RevokedAt is not null) return ServiceResult<Empty>.Ok(Empty.Value);

        link.RevokedAt = DateTimeOffset.UtcNow;
        audit.Add(scope.CompanyId, scope.UserId, "quote_share_link", link.Id, "revoke",
            after: new { quoteId, link.TokenPrefix });
        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<Empty>.Ok(Empty.Value);
    }

    /// <summary>
    /// 客戶免登入檢視報價單公開內容（零內部成本欄位），必要時先要求輸入存取驗證碼。
    /// </summary>
    /// <param name="request">分享權杖與選填驗證碼。</param>
    /// <param name="clientIp">客戶端來源 IP。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>需要驗證碼的精簡回應，或完整公開報價單資料。</returns>
    public async Task<ServiceResult<object>> PublicViewAsync(PublicQuoteAccessRequest request, string? clientIp, CancellationToken cancellationToken)
    {
        if (!CheckIpRateLimit(clientIp))
            return new ServiceResult<object>(StatusCodes.Status429TooManyRequests, null, "存取過於頻繁，請稍後再試。");

        var resolved = await ResolvePublicLinkAsync(request.Token, request.Pin, clientIp, track: true, cancellationToken);
        if (resolved.Error is not null) return resolved.Error;

        var (link, quote, company) = resolved.Data!.Value;
        if (resolved.RequiresPin)
        {
            return ServiceResult<object>.Ok(new
            {
                requiresPin = true,
                companyName = company.Name,
                quoteNo = quote.RevisionNo > 0 ? $"{quote.QuoteNo}-R{quote.RevisionNo}" : quote.QuoteNo,
            });
        }

        var now = DateTimeOffset.UtcNow;
        link.ViewCount += 1;
        link.FirstViewedAt ??= now;
        link.LastViewedAt = now;
        link.LastViewedIp = TruncateIp(clientIp);
        await db.SaveChangesAsync(cancellationToken);

        var canRespond = CanClientRespond(link, quote, now);
        return ServiceResult<object>.Ok(new
        {
            requiresPin = false,
            canRespond,
            allowRespond = link.AllowRespond,
            expiresAt = link.ExpiresAt,
            company = new
            {
                company.Name,
                company.EnglishName,
                company.TaxId,
                company.Phone,
                company.Address,
            },
            quote = BuildPublicQuoteDto(quote),
            response = link.RespondedAction is null
                ? null
                : new
                {
                    action = link.RespondedAction,
                    respondedAt = link.RespondedAt,
                    responderName = link.ResponderName,
                    responderTitle = link.ResponderTitle,
                    note = link.ResponderNote,
                    signatureDataUrl = link.SignatureDataUrl,
                },
        });
    }

    /// <summary>
    /// 客戶免登入下載官方報價單 PDF（使用既有正式報價 PDF 範本，不含任何內部成本）。
    /// </summary>
    /// <param name="request">分享權杖與選填驗證碼。</param>
    /// <param name="clientIp">客戶端來源 IP。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>PDF 位元組與建議檔名，或對應錯誤狀態。</returns>
    public async Task<ServiceResult<(byte[] Bytes, string FileName)>> PublicPdfAsync(
        PublicQuoteAccessRequest request,
        string? clientIp,
        CancellationToken cancellationToken)
    {
        if (!CheckIpRateLimit(clientIp))
            return new ServiceResult<(byte[] Bytes, string FileName)>(StatusCodes.Status429TooManyRequests, default, "存取過於頻繁，請稍後再試。");

        var resolved = await ResolvePublicLinkAsync(request.Token, request.Pin, clientIp, track: false, cancellationToken);
        if (resolved.Error is not null)
            return new ServiceResult<(byte[] Bytes, string FileName)>(resolved.Error.Status, default, resolved.Error.Message);
        if (resolved.RequiresPin)
            return ServiceResult<(byte[] Bytes, string FileName)>.Forbidden("請先輸入正確的存取驗證碼。");

        var (link, quote, company) = resolved.Data!.Value;
        var logo = await logos.GetBytesAsync(company.LogoFileId, cancellationToken);
        var bytes = QuotePdf.Render(
            new QuotePdfCompany(company.Name, company.TaxId, company.Phone, company.Address, company.EnglishName, logo),
            quote);

        audit.Add(link.CompanyId, null, "quote", quote.Id, "public_export_pdf",
            after: new { quote.QuoteNo, quote.RevisionNo, linkId = link.Id });
        await db.SaveChangesAsync(cancellationToken);

        var rev = quote.RevisionNo > 0 ? $"{quote.QuoteNo}-R{quote.RevisionNo}" : quote.QuoteNo;
        var safeClient = string.Concat(quote.ClientName.Split(Path.GetInvalidFileNameChars()));
        return ServiceResult<(byte[] Bytes, string FileName)>.Ok((bytes, $"報價單_{rev}_{safeClient}.pdf"));
    }

    /// <summary>
    /// 客戶線上提交簽回接受或婉拒：驗證資格、儲存簽核存證、自動回寫報價與專案狀態並通知專案負責人。
    /// </summary>
    /// <param name="request">簽核動作、簽核人資訊與選填手寫簽名。</param>
    /// <param name="clientIp">客戶端來源 IP。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>簽核完成後之憑證摘要。</returns>
    public async Task<ServiceResult<object>> PublicRespondAsync(
        PublicQuoteRespondRequest request,
        string? clientIp,
        CancellationToken cancellationToken)
    {
        if (!CheckIpRateLimit(clientIp))
            return new ServiceResult<object>(StatusCodes.Status429TooManyRequests, null, "存取過於頻繁，請稍後再試。");

        var action = request.Action?.Trim();
        if (action is not ("accept" or "reject"))
            return ServiceResult<object>.BadRequest("回覆動作只能是 accept 或 reject。");
        if (string.IsNullOrWhiteSpace(request.ResponderName))
            return ServiceResult<object>.BadRequest("請填寫簽核人姓名。");
        if (request.ResponderName.Trim().Length > 100)
            return ServiceResult<object>.BadRequest("簽核人姓名不可超過 100 字。");
        if (action == "reject" && string.IsNullOrWhiteSpace(request.Note))
            return ServiceResult<object>.BadRequest("婉拒報價時請填寫原因或建議。");
        if (QuoteShareRules.ValidateSignatureDataUrl(request.SignatureDataUrl) is string sigError)
            return ServiceResult<object>.BadRequest(sigError);

        var resolved = await ResolvePublicLinkAsync(request.Token, request.Pin, clientIp, track: true, cancellationToken);
        if (resolved.Error is not null) return resolved.Error;
        if (resolved.RequiresPin) return ServiceResult<object>.Forbidden("請先輸入正確的存取驗證碼。");

        var (link, quote, _) = resolved.Data!.Value;
        var now = DateTimeOffset.UtcNow;
        if (!link.AllowRespond) return ServiceResult<object>.BadRequest("此報價連結僅供檢視，未開放線上簽回。");
        if (link.RespondedAction is not null) return ServiceResult<object>.Conflict("此報價連結已完成簽核回覆，無法重複提交。");
        if (!quote.IsLatest || quote.Status is not (QuoteStatuses.Sent or QuoteStatuses.Approved))
            return ServiceResult<object>.BadRequest("此報價單目前狀態已無法進行線上簽回，請聯繫業務窗口確認最新版本。");

        if (action == "accept")
        {
            var existingAccepted = await db.Quotes.AsNoTracking()
                .Where(value => value.ProjectId == quote.ProjectId && value.Id != quote.Id && value.Status == QuoteStatuses.Accepted)
                .Select(value => new { value.QuoteNo, value.RevisionNo })
                .FirstOrDefaultAsync(cancellationToken);
            if (existingAccepted is not null)
                return ServiceResult<object>.BadRequest("本專案已有其他定案報價，無法重複接受。");
        }

        var project = await db.Projects.SingleOrDefaultAsync(value => value.Id == quote.ProjectId, cancellationToken);
        if (project is null) return ServiceResult<object>.NotFound("找不到對應專案。");

        var responderName = request.ResponderName.Trim();
        var responderTitle = CleanOptional(request.ResponderTitle, 100);
        var note = CleanOptional(request.Note, 2000);
        var signature = string.IsNullOrWhiteSpace(request.SignatureDataUrl) ? null : request.SignatureDataUrl;
        var normalizedAction = action == "accept" ? "accepted" : "rejected";
        var fromStatus = quote.Status;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        link.RespondedAction = normalizedAction;
        link.RespondedAt = now;
        link.ResponderName = responderName;
        link.ResponderTitle = responderTitle;
        link.ResponderNote = note;
        link.ResponderIp = TruncateIp(clientIp);
        link.SignatureDataUrl = signature;

        if (action == "accept")
        {
            quote.Status = QuoteStatuses.Accepted;
            quote.AcceptedAt = now;
            quote.StatusReason = string.IsNullOrWhiteSpace(note)
                ? $"客戶線上簽回：{responderName}"
                : $"客戶線上簽回：{responderName}（{note}）";

            var otherQuotes = await db.Quotes
                .Where(value => value.ProjectId == quote.ProjectId && value.Id != quote.Id && OpenQuoteStatuses.Contains(value.Status))
                .ToListAsync(cancellationToken);
            foreach (var other in otherQuotes) other.Status = QuoteStatuses.Superseded;

            project.ContractAmount = quote.NetAmount;
            project.ContractTotal = quote.Total;
            project.UpdatedBy = link.CreatedBy;
            project.UpdatedAt = now;
            if (project.Status is ProjectStatuses.Draft or ProjectStatuses.Quoting or ProjectStatuses.Lost)
            {
                db.ProjectStatusHistories.Add(new ProjectStatusHistory
                {
                    ProjectId = project.Id,
                    FromStatus = project.Status,
                    ToStatus = ProjectStatuses.Won,
                    Reason = $"客戶線上簽回接受報價 {(quote.RevisionNo > 0 ? $"{quote.QuoteNo}-R{quote.RevisionNo}" : quote.QuoteNo)}（{responderName}）",
                    ChangedBy = link.CreatedBy,
                });
                project.Status = ProjectStatuses.Won;
                project.WonAt = now;
            }
        }
        else
        {
            quote.Status = QuoteStatuses.Rejected;
            quote.RejectedAt = now;
            quote.StatusReason = $"客戶線上婉拒（{responderName}）：{note}";
        }

        quote.UpdatedAt = now;

        // 通知專案負責人與連結建立者（去重；同日同類型若已存在則重設未讀並更新時間）
        var notificationType = action == "accept" ? NotificationTypes.QuoteClientAccepted : NotificationTypes.QuoteClientRejected;
        var today = BusinessTime.Today;
        var recipients = new[] { project.OwnerUserId, link.CreatedBy }.Distinct().ToList();
        foreach (var recipientId in recipients)
        {
            var existingNote = await db.Notifications
                .SingleOrDefaultAsync(value =>
                    value.UserId == recipientId
                    && value.Type == notificationType
                    && value.ProjectId == project.Id
                    && value.DueOn == today,
                    cancellationToken);
            if (existingNote is not null)
            {
                existingNote.ReadAt = null;
                existingNote.CreatedAt = now;
            }
            else
            {
                db.Notifications.Add(new Notification
                {
                    UserId = recipientId,
                    Type = notificationType,
                    ProjectId = project.Id,
                    DueOn = today,
                    CreatedAt = now,
                });
            }
        }

        audit.Add(link.CompanyId, null, "quote", quote.Id, action == "accept" ? "client_accept" : "client_reject",
            after: new
            {
                from = fromStatus,
                to = quote.Status,
                quote.QuoteNo,
                quote.RevisionNo,
                responderName,
                responderTitle,
                note,
                hasSignature = signature is not null,
                linkId = link.Id,
            });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return ServiceResult<object>.Ok(new
        {
            quoteStatus = quote.Status,
            response = new
            {
                action = link.RespondedAction,
                respondedAt = link.RespondedAt,
                responderName = link.ResponderName,
                responderTitle = link.ResponderTitle,
                note = link.ResponderNote,
                signatureDataUrl = link.SignatureDataUrl,
            },
        });
    }

    private async Task<(bool RequiresPin, (QuoteShareLink Link, Quote Quote, Company Company)? Data, ServiceResult<object>? Error)> ResolvePublicLinkAsync(
        string? rawToken,
        string? pin,
        string? clientIp,
        bool track,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
            return (false, null, ServiceResult<object>.NotFound("報價分享連結無效或已失效。"));

        var hash = QuoteShareRules.HashToken(rawToken.Trim());
        var linkQuery = db.QuoteShareLinks.IgnoreQueryFilters().Where(value => value.TokenHash == hash);
        var link = await (track ? linkQuery : linkQuery.AsNoTracking()).SingleOrDefaultAsync(cancellationToken);
        if (link is null)
            return (false, null, ServiceResult<object>.NotFound("報價分享連結無效或已失效。"));

        var now = DateTimeOffset.UtcNow;
        if (link.RevokedAt is not null)
            return (false, null, new ServiceResult<object>(StatusCodes.Status410Gone, null, "此報價連結已被業務窗口撤銷，請聯繫對方索取最新連結。"));
        if (link.ExpiresAt < now && link.RespondedAction is null)
            return (false, null, new ServiceResult<object>(StatusCodes.Status410Gone, null, "此報價連結已超過有效期限，請聯繫業務窗口重新產生連結。"));

        // 驗證權杖有效後立即將目前請求鎖定在該連結所屬公司，確保後續所有 EF Core 查詢受公司隔離保護。
        companyContext.UseCompany(link.CompanyId);

        var company = await db.Companies.AsNoTracking().SingleOrDefaultAsync(value => value.Id == link.CompanyId, cancellationToken);
        var quoteQuery = db.Quotes.Include(value => value.Items.OrderBy(item => item.SortOrder)).Where(value => value.Id == link.QuoteId);
        var quote = await (track ? quoteQuery : quoteQuery.AsNoTracking()).SingleOrDefaultAsync(cancellationToken);
        if (company is null || quote is null || !ShareableStatuses.Contains(quote.Status))
            return (false, null, ServiceResult<object>.NotFound("找不到可檢視的報價單。"));

        if (link.PinHash is not null)
        {
            if (string.IsNullOrWhiteSpace(pin))
                return (true, (link, quote, company), null);

            // 在進入高耗時 PBKDF2 驗算前先以原子滑動窗扣抵嘗試額度，防止高併發同時繞過次數上限猜測 PIN。
            if (!TryConsumePinAttempt(link.Id, clientIp))
                return (false, null, new ServiceResult<object>(StatusCodes.Status429TooManyRequests, null, "驗證碼嘗試次數過多，請 15 分鐘後再試。"));

            if (!QuoteShareRules.VerifyPin(pin, link.PinHash))
                return (false, null, ServiceResult<object>.Forbidden("驗證碼錯誤，請重新確認。"));
        }

        return (false, (link, quote, company), null);
    }

    private static bool CanClientRespond(QuoteShareLink link, Quote quote, DateTimeOffset now) =>
        link.AllowRespond
        && link.RevokedAt is null
        && link.RespondedAction is null
        && link.ExpiresAt >= now
        && quote.IsLatest
        && quote.Status is QuoteStatuses.Sent or QuoteStatuses.Approved;

    /// <summary>
    /// 組裝對外公開報價單 DTO；嚴格排除 UnitCost、CostTotal、GrossMargin 等任何內部成本敏感欄位。
    /// </summary>
    private static object BuildPublicQuoteDto(Quote quote) => new
    {
        quote.QuoteNo,
        quote.RevisionNo,
        quote.Status,
        quote.IsLatest,
        quote.Title,
        quote.QuoteDate,
        quote.ValidUntil,
        quote.ClientName,
        quote.ClientTaxId,
        quote.ClientAddress,
        quote.ContactName,
        quote.ContactPhone,
        quote.ContactEmail,
        quote.Currency,
        quote.DiscountType,
        quote.DiscountValue,
        quote.TaxType,
        quote.TaxIncluded,
        quote.TaxRate,
        quote.Subtotal,
        quote.DiscountAmount,
        quote.NetAmount,
        quote.TaxAmount,
        quote.Total,
        quote.PaymentTerms,
        quote.DeliveryTerms,
        quote.Terms,
        quote.Note,
        items = quote.Items.OrderBy(item => item.SortOrder).Select(item => new
        {
            item.SortOrder,
            item.LineType,
            item.ItemCode,
            item.Name,
            item.Spec,
            item.Unit,
            item.Quantity,
            item.UnitPrice,
            item.DiscountRate,
            item.Amount,
            item.Remark,
        }),
    };

    private static string ResolveLinkStatus(QuoteShareLink link, DateTimeOffset now)
    {
        if (link.RespondedAction == "accepted") return "accepted";
        if (link.RespondedAction == "rejected") return "rejected";
        if (link.RevokedAt is not null) return "revoked";
        if (link.ExpiresAt < now) return "expired";
        return "active";
    }

    private bool CheckIpRateLimit(string? clientIp) =>
        rateGate.TryPass($"quote-portal:ip:{clientIp ?? "unknown"}", PublicRateLimitPerMinute, TimeSpan.FromMinutes(1));

    private bool TryConsumePinAttempt(Guid linkId, string? clientIp) =>
        rateGate.TryPass($"quote-portal:pin-ip:{linkId}:{clientIp ?? "unknown"}", PinAttemptLimitPerIp15Min, TimeSpan.FromMinutes(15))
        && rateGate.TryPass($"quote-portal:pin-link:{linkId}", PinAttemptLimitPerLink15Min, TimeSpan.FromMinutes(15));

    private static string? CleanOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
    }

    private static string? TruncateIp(string? ip) =>
        string.IsNullOrWhiteSpace(ip) ? null : ip.Length > 64 ? ip[..64] : ip;
}
