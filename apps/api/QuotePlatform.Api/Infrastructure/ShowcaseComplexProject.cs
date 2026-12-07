using Microsoft.EntityFrameworkCore;
using QuotePlatform.Api.Modules.ProjectDocuments;
using QuotePlatform.Api.Modules.Quotes;

namespace QuotePlatform.Api.Infrastructure;

/// <summary>
/// 展示公司裡條件最複雜的一個專案「北區物流中心智慧化建置」，一次涵蓋報價到成本的各種組合：
/// 含稅主約報價（R0 → R1 改版、分段標題與備註列、單項折扣與整單折讓、比例與固定金額混合的五期付款）、
/// 外加稅的追加報價、尚待客戶回覆的維護報價、兩張訂單、一張出貨單對應多期以及一期拆到多張出貨單、已取消的出貨單、
/// 預開與作廢重開的發票、已出貨未開票的待開發票、各類別的實際成本（略超出預估成本），以及附約定時間的跟進待辦。
/// </summary>
/// <remarks>
/// 同一個類別另外建立一個小專案「辦公室網路汰換（多開發票範例）」，示範開票超過已出貨的各種原因（重複開立、預開）
/// 與另一張訂單的待補開發票同時出現。
/// 與 <see cref="ShowcaseSeeder"/> 分開，是為了在展示公司已存在時（開發機不想整個重置）也能由 Seeder 補上；
/// 已經有同名專案（含已刪除）就不再建立。金額由 <see cref="QuoteCalculator"/>、<see cref="QuotePaymentSchedule"/>
/// 與 <see cref="OrderRules"/> 計算，與正式流程同一套規則；日期都從執行當天往回推算。
/// </remarks>
public sealed class ShowcaseComplexProject(QuoteDbContext db, CompanyContext companyContext, NumberSequenceService numbers, ILogger<ShowcaseComplexProject> logger)
{
    /// <summary>複雜組合專案的名稱；以此判斷是否已建立。</summary>
    public const string ProjectName = "北區物流中心智慧化建置";

    /// <summary>多開發票範例專案的名稱；以此判斷是否已建立。</summary>
    public const string InvoiceExampleName = "辦公室網路汰換（多開發票範例）";

    // 主約議價後的含稅總價；整單折讓金額由明細小計倒推，讓總價剛好是整數。
    private const decimal MainContractTotal = 1_900_000m;

    private const string InvoicePrefix = "QD-";
    private const int InvoiceBase = 62_410_000;

    private readonly DateOnly today = BusinessTime.Today;
    private readonly Dictionary<string, Guid> users = [];
    private Dictionary<string, Product> products = [];
    private List<ClientContact> contacts = [];
    private Client client = null!;
    private CompanySetting setting = null!;
    private Guid companyId;
    private Guid owner;
    private int invoiceSerial;
    private int shipmentSerial;

    /// <summary>展示公司存在時，分別補上還沒有的展示專案；缺少展示公司的帳號、客戶或品項（被改過）時略過並記錄警告。</summary>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    public async Task EnsureAsync(CancellationToken cancellationToken)
    {
        var company = await db.Companies.SingleOrDefaultAsync(value => value.Slug == ShowcaseSeeder.Slug, cancellationToken);
        if (company is null) return;
        companyId = company.Id;
        companyContext.UseCompany(companyId);
        async Task<bool> ExistsAsync(string name) =>
            await db.Projects.IgnoreQueryFilters().AnyAsync(value => value.CompanyId == companyId && value.Name == name, cancellationToken);
        var needComplex = !await ExistsAsync(ProjectName);
        var needExample = !await ExistsAsync(InvoiceExampleName);
        if (!needComplex && !needExample) return;
        if (!await LoadAsync(cancellationToken))
        {
            logger.LogWarning("未建立展示專案：展示公司的帳號、客戶或品項已被修改，請執行 --reset-demo-data。");
            return;
        }

        if (needComplex) await AddComplexProjectAsync(cancellationToken);
        if (needExample) await AddInvoiceExampleAsync(cancellationToken);
    }

    private async Task AddComplexProjectAsync(CancellationToken cancellationToken)
    {
        var project = await AddProjectAsync(ProjectName, "北區物流中心三棟倉庫的網路骨幹、無線覆蓋與監控系統，分四批進場不影響出貨；施工中追加冷凍倉儲區，另立追加訂單。", 2_000_000m, -150, -105, 25, withMembers: true, cancellationToken);
        var (main, extra) = await AddQuotesAsync(project, cancellationToken);
        var mainOrder = await AddOrderAsync(main, T(-105), "主約：分四批出貨；保留款於保固期滿後請款", cancellationToken);
        var extraOrder = await AddOrderAsync(extra, T(-50), "追加工程：冷凍倉儲區，與主約分開請款", cancellationToken);
        AddShipmentsAndInvoices(project, mainOrder, extraOrder);
        await AddWarrantiesAsync(project, mainOrder, cancellationToken);
        AddExpenses(project);
        AddFollowUps(project);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("已建立展示專案「{Name}」。", ProjectName);
    }

    /// <summary>
    /// 多開發票範例：訂單一（外加稅，三期）第一批出貨只有 104,475（含稅），卻開了三張發票——正確的一張、
    /// 預開還沒出貨的驗收款、以及誤重複開立的一張，所以多開 167,160；訂單二出貨後還沒開票，所以同時有待補開 82,950。
    /// </summary>
    private async Task AddInvoiceExampleAsync(CancellationToken cancellationToken)
    {
        var project = await AddProjectAsync(
            InvoiceExampleName,
            "示範開票超過已出貨的情況：訂單一預開驗收款又重複開立同一批發票（多開），訂單二已出貨還沒開票（待補開）；兩者各自計算、不互相抵銷。",
            250_000m, -60, -46, 30, withMembers: false, cancellationToken);

        var main = NewQuote(project, T(-55), "辦公室網路汰換", taxIncluded: false);
        Line(main, "NW-SW48", 2);
        Line(main, "NW-AP6", 10);
        Line(main, "SV-INST", 1);
        QuoteCalculator.Apply(main);
        Schedule(main, ("訂金", 30m, "簽約後 7 天內"), ("設備到貨", 40m, "簽約後 30 天內到貨"), ("驗收款", 30m, "驗收完成後"));
        main.QuoteNo = await NextQuoteNoAsync(main.QuoteDate, cancellationToken);
        Advance(main, QuoteStatuses.Accepted, T(-48));
        db.Quotes.Add(main);

        var extra = NewQuote(project, T(-40), "辦公室網路汰換 追加：會議室佈線", taxIncluded: false);
        Line(extra, "CB-CAT6", 30);
        Line(extra, "SV-INST", 1);
        QuoteCalculator.Apply(extra);
        Schedule(extra, ("全額", 100m, "簽約後 14 天內完工"));
        extra.QuoteNo = await NextQuoteNoAsync(extra.QuoteDate, cancellationToken);
        Advance(extra, QuoteStatuses.Accepted, T(-38));
        db.Quotes.Add(extra);

        project.ContractAmount = main.NetAmount + extra.NetAmount;
        project.ContractTotal = main.Total + extra.Total;
        project.WonAt = main.AcceptedAt;
        ChangeStatus(project, ProjectStatuses.InProgress, $"簽訂訂單（依報價 {main.QuoteNo}）", main.AcceptedAt!.Value);

        var order1 = await AddOrderAsync(main, T(-46), "示範：開票超過已出貨", cancellationToken);
        var order2 = await AddOrderAsync(extra, T(-37), "示範：已出貨尚未開票", cancellationToken);
        const int deposit = 0, arrival = 1, acceptance = 2;

        var shipment = AddShipment(project, order1, T(-30), "delivered", 0, "第一批：交換器與基地台（訂金全額加到貨 50%）", (deposit, 1m), (arrival, 0.5m));
        var shipped = Allocated(order1, (deposit, 1m), (arrival, 0.5m));
        AddInvoice(project, order1, T(-29), shipped, $"第一批出貨（{shipment.ShipmentNo}）");
        AddInvoice(project, order1, T(-20), Allocated(order1, (acceptance, 1m)), "預開驗收款 30%（尚未出貨，等驗收出貨後沖抵）");
        AddInvoice(project, order1, T(-27), shipped, $"第一批出貨（{shipment.ShipmentNo}）重複開立（誤開，應作廢）");

        AddShipment(project, order2, T(-20), "shipped", 1, "追加：會議室佈線完工", (0, 1m));
        AddFollowUp(project, "與會計確認訂單一的重複發票處理", "訂單一多開 167,160：預開的驗收款待驗收出貨後沖抵，重複開立的那張要作廢重開。", T(-3), 10, T(1), new TimeOnly(15, 0));
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("已建立展示專案「{Name}」。", InvoiceExampleName);
    }

    private void AddFollowUp(Project project, string summary, string content, DateOnly createdOn, int hour, DateOnly next, TimeOnly nextTime)
    {
        var at = At(createdOn, hour);
        db.ProjectFollowUps.Add(new ProjectFollowUp
        {
            ProjectId = project.Id,
            Type = FollowUpTypes.Call,
            ContactId = contacts[0].Id,
            ContactName = contacts[0].Name,
            Summary = summary,
            Content = content,
            NextFollowUpOn = next,
            NextFollowUpTime = nextTime,
            Status = FollowUpStatuses.Pending,
            CreatedBy = owner,
            CreatedAt = at,
            UpdatedAt = at,
        });
        project.LastFollowUpAt = at;
        project.NextFollowUpOn = next;
    }

    private async Task<bool> LoadAsync(CancellationToken cancellationToken)
    {
        // 用 List 而不是陣列：.NET 10 對陣列的 Contains 會改走 ReadOnlySpan 的擴充方法，EF Core 無法翻譯。
        List<string> accounts = ["sc-ceo", "sc-manager", "sc-david", "sc-finance", "sc-engineer"];
        foreach (var user in await db.Users.Where(value => accounts.Contains(value.Account)).Select(value => new { value.Account, value.Id }).ToListAsync(cancellationToken))
        {
            users[user.Account[3..]] = user.Id;
        }
        var found = await db.Clients.SingleOrDefaultAsync(value => value.ShortName == "北辰物流", cancellationToken);
        List<string> codes = ["NW-SW48", "NW-FW1", "NW-AP6", "CM-IP4K", "CM-NVR32", "CB-CAT6", "SV-INST", "SV-MA1Y"];
        products = await db.Products.Where(value => codes.Contains(value.Code!)).ToDictionaryAsync(value => value.Code!, cancellationToken);
        if (users.Count != accounts.Count || found is null || products.Count != codes.Count) return false;
        client = found;
        contacts = await db.ClientContacts.Where(value => value.ClientId == client.Id).OrderBy(value => value.SortOrder).ToListAsync(cancellationToken);
        if (contacts.Count < 2) return false;
        setting = await db.CompanySettings.SingleAsync(cancellationToken);
        owner = users["david"];
        // 兩個展示專案可能在不同次啟動才建立（或使用者已手動開過發票），發票號碼要接在公司現有的最大號碼後面，否則會撞唯一索引。
        var used = await db.ProjectInvoices.IgnoreQueryFilters()
            .Where(value => value.CompanyId == companyId && value.InvoiceNo.StartsWith(InvoicePrefix))
            .Select(value => value.InvoiceNo).ToListAsync(cancellationToken);
        invoiceSerial = used.Select(value => int.TryParse(value[InvoicePrefix.Length..], out var number) ? number - InvoiceBase : 0).DefaultIfEmpty(0).Max();
        return true;
    }

    private async Task<Project> AddProjectAsync(string name, string description, decimal expected, int createdDays, int startDays, int endDays, bool withMembers, CancellationToken cancellationToken)
    {
        var created = T(createdDays);
        var department = await db.CompanyMemberships.Where(value => value.CompanyId == companyId && value.UserId == owner).Select(value => value.DepartmentId).SingleAsync(cancellationToken);
        var project = new Project
        {
            ProjectNo = await numbers.NextAsync(companyId, "project", $"P{created.Year}-", created.Year.ToString(), 4, cancellationToken),
            Name = name,
            ClientId = client.Id,
            DepartmentId = department!.Value,
            OwnerUserId = owner,
            ExpectedAmount = expected,
            Description = description,
            StartDate = T(startDays),
            EndDate = T(endDays),
            CreatedBy = owner,
            CreatedAt = At(created, 10),
        };
        db.Projects.Add(project);
        db.ProjectStatusHistories.Add(new ProjectStatusHistory { ProjectId = project.Id, ToStatus = ProjectStatuses.Evaluating, ChangedBy = owner, ChangedAt = project.CreatedAt });
        foreach (var (member, role) in withMembers ? new[] { ("manager", ProjectRoles.Manager), ("engineer", ProjectRoles.Viewer) } : [])
        {
            db.ProjectMembers.Add(new ProjectMember { ProjectId = project.Id, UserId = users[member], CompanyId = companyId, ProjectRole = role, AddedBy = owner, AddedAt = At(created, 11) });
        }
        return project;
    }

    /// <summary>主約 R0（原價、三期）→ R1（折讓、五期）定案；追加報價定案；年度維護報價已送出待回覆。</summary>
    private async Task<(Quote Main, Quote Extra)> AddQuotesAsync(Project project, CancellationToken cancellationToken)
    {
        var first = MainQuote(project, T(-130));
        Schedule(first, ("訂金", 30m, "簽約後 7 天內提交施工計畫"), ("設備到貨", 40m, "簽約後 45 天內分批到貨"), ("驗收款", 30m, "全區測試完成後辦理驗收"));
        first.QuoteNo = await NextQuoteNoAsync(first.QuoteDate, cancellationToken);
        Advance(first, QuoteStatuses.Sent, null);
        first.Status = QuoteStatuses.Superseded;
        first.IsLatest = false;
        db.Quotes.Add(first);

        var main = MainQuote(project, T(-118));
        main.DiscountType = QuoteDiscountTypes.Amount;
        main.DiscountValue = main.Subtotal - MainContractTotal;
        QuoteCalculator.Apply(main);
        Schedule(main,
            ("訂金", 20m, "簽約後 7 天內提交施工計畫與進度表"),
            ("第一批設備到貨", 30m, "網路交換器、防火牆與佈線材料，簽約後 30 天內到貨"),
            ("第二批設備到貨", 30m, "無線基地台與監控設備，第一批到貨後 45 天內分批交貨"),
            ("驗收款", 15m, "全區系統測試完成後 14 天內辦理驗收"));
        // 保留款以固定金額輸入（比例與金額混合）：補足到含稅總價，保固期滿才請款。
        main.PaymentSchedule.Add(new QuotePaymentTerm
        {
            QuoteId = main.Id,
            SortOrder = main.PaymentSchedule.Count,
            Description = "保固保留款",
            InputMode = QuotePaymentInputModes.Amount,
            Amount = QuotePaymentSchedule.Base(main) - main.PaymentSchedule.Sum(value => value.Amount),
            DeliveryTerms = "保固期滿 24 個月且無待修事項後支付",
        });
        QuotePaymentSchedule.Recalculate(main);
        main.QuoteNo = first.QuoteNo;
        main.RevisionNo = 1;
        main.RevisionOfId = first.Id;
        main.Source = QuoteSources.Copy;
        main.Note = "本報價單價均為含稅價；議價後整單折讓，總價含稅新台幣 190 萬元整。";
        Advance(main, QuoteStatuses.Accepted, T(-110));
        db.Quotes.Add(main);

        var extra = NewQuote(project, T(-60), "北區物流中心 追加工程：冷凍倉儲區無線網路", taxIncluded: false);
        Section(extra, "追加：冷凍倉儲區（-25°C）");
        Line(extra, "NW-AP6", 12, remark: "耐低溫型，含防凍外殼");
        Line(extra, "CB-CAT6", 60);
        Line(extra, "SV-INST", 1, discountRate: 20, remark: "併同主約施工，安裝費八折");
        QuoteCalculator.Apply(extra);
        Schedule(extra, ("簽約款", 50m, "簽約後 14 天內進場施工"), ("完工款", 50m, "冷凍倉完工測試後 7 天內"));
        extra.QuoteNo = await NextQuoteNoAsync(extra.QuoteDate, cancellationToken);
        Advance(extra, QuoteStatuses.Accepted, T(-52));
        db.Quotes.Add(extra);

        var maintenance = NewQuote(project, T(-6), "北區物流中心 年度維護合約（第一年）", taxIncluded: false);
        Line(maintenance, "SV-MA1Y", 1, remark: "保固期間外的軟體更新與每季保養");
        QuoteCalculator.Apply(maintenance);
        maintenance.PaymentTerms = "簽約後一次付清";
        maintenance.QuoteNo = await NextQuoteNoAsync(maintenance.QuoteDate, cancellationToken);
        Advance(maintenance, QuoteStatuses.Sent, null);
        db.Quotes.Add(maintenance);

        // 與 QuoteContractRules 相同：合約金額是所有定案報價的合計。
        project.ContractAmount = main.NetAmount + extra.NetAmount;
        project.ContractTotal = main.Total + extra.Total;
        project.WonAt = main.AcceptedAt;
        ChangeStatus(project, ProjectStatuses.InProgress, $"簽訂訂單（依報價 {main.QuoteNo}-R1）", main.AcceptedAt!.Value);
        return (main, extra);
    }

    private Quote MainQuote(Project project, DateOnly quoteDate)
    {
        var quote = NewQuote(project, quoteDate, "北區物流中心 網路、無線與監控整合建置", taxIncluded: true);
        Section(quote, "一、網路骨幹");
        Line(quote, "NW-SW48", 6);
        Line(quote, "NW-FW1", 2, discountRate: 10, remark: "雙機備援，第二台九折");
        Section(quote, "二、無線網路");
        Line(quote, "NW-AP6", 40);
        Section(quote, "三、監控系統");
        Line(quote, "CM-IP4K", 48);
        Line(quote, "CM-NVR32", 2);
        Section(quote, "四、施工與服務");
        Line(quote, "CB-CAT6", 320);
        Line(quote, "SV-INST", 3);
        quote.Items.Add(new QuoteItem { QuoteId = quote.Id, SortOrder = quote.Items.Count + 1, LineType = QuoteLineTypes.Note, Name = "倉儲區高架作業需搭配升降車，費用已含於施工項目；夜間施工另計。" });
        QuoteCalculator.Apply(quote);
        return quote;
    }

    private Quote NewQuote(Project project, DateOnly quoteDate, string title, bool taxIncluded)
    {
        var contact = contacts[0];
        return new Quote
        {
            ProjectId = project.Id,
            ClientId = client.Id,
            Title = title,
            QuoteDate = quoteDate,
            ValidUntil = quoteDate.AddDays(setting.QuoteValidDays),
            ClientName = client.InvoiceTitle ?? client.Name,
            ClientAddress = client.InvoiceAddress ?? client.Address,
            ContactName = contact.Name,
            ContactPhone = contact.Phone ?? client.Phone,
            ContactEmail = contact.Email,
            Currency = setting.DefaultCurrency,
            TaxRate = setting.DefaultTaxRate,
            TaxIncluded = taxIncluded,
            Terms = setting.DefaultTerms,
            CreatedBy = owner,
            CreatedAt = At(quoteDate, 14),
            UpdatedBy = owner,
            UpdatedAt = At(quoteDate, 14),
        };
    }

    private static void Section(Quote quote, string name) =>
        quote.Items.Add(new QuoteItem { QuoteId = quote.Id, SortOrder = quote.Items.Count + 1, LineType = QuoteLineTypes.Section, Name = name });

    private void Line(Quote quote, string code, decimal quantity, decimal discountRate = 0, string? remark = null)
    {
        var product = products[code];
        var digits = QuoteCalculator.Digits(quote.Currency);
        quote.Items.Add(new QuoteItem
        {
            QuoteId = quote.Id,
            SortOrder = quote.Items.Count + 1,
            LineType = QuoteLineTypes.Item,
            ProductId = product.Id,
            ItemCode = product.Code,
            Name = product.Name,
            Spec = product.Spec,
            Unit = product.Unit,
            Quantity = quantity,
            // 品項價目是未稅價；含稅報價的單價要換算成含稅。成本一律未稅，毛利以未稅金額計。
            UnitPrice = quote.TaxIncluded ? QuoteCalculator.Round(product.DefaultPrice * (1 + quote.TaxRate / 100m), digits) : product.DefaultPrice,
            UnitCost = product.DefaultCost,
            DiscountRate = discountRate,
            Remark = remark,
        });
    }

    private static void Schedule(Quote quote, params (string Description, decimal Percent, string? Delivery)[] rows)
    {
        quote.PaymentTerms = null;
        quote.DeliveryTerms = null;
        quote.PaymentSchedule = rows.Select((row, index) => new QuotePaymentTerm
        {
            QuoteId = quote.Id,
            SortOrder = index,
            Description = row.Description,
            InputMode = QuotePaymentInputModes.Percent,
            Percent = row.Percent,
            DeliveryTerms = row.Delivery,
        }).ToList();
        QuotePaymentSchedule.Recalculate(quote);
    }

    private Task<string> NextQuoteNoAsync(DateOnly quoteDate, CancellationToken cancellationToken) =>
        numbers.NextByPatternAsync(
            companyId,
            "quote",
            setting.QuoteNumberPattern,
            quoteDate,
            candidate => db.Quotes.IgnoreQueryFilters().AnyAsync(value => value.CompanyId == companyId && value.QuoteNo == candidate, cancellationToken),
            cancellationToken);

    /// <summary>與 <see cref="ShowcaseSeeder"/> 相同：補上沿途每一關的時間與經手人，核准一律由業務主管。</summary>
    private void Advance(Quote quote, string target, DateOnly? decidedOn)
    {
        var day = quote.QuoteDate;
        quote.SubmittedBy = owner;
        quote.SubmittedAt = At(day, 15);
        quote.ApprovedBy = users["manager"];
        quote.ApprovedAt = At(day, 17);
        quote.SentAt = At(day.AddDays(1), 10);
        if (target == QuoteStatuses.Accepted) quote.AcceptedAt = At(decidedOn!.Value, 11);
        quote.Status = target;
        quote.UpdatedAt = quote.AcceptedAt ?? quote.SentAt.Value;
    }

    private async Task<ProjectOrder> AddOrderAsync(Quote quote, DateOnly orderDate, string note, CancellationToken cancellationToken)
    {
        var orderNo = await numbers.NextAsync(companyId, "order", $"O{orderDate:yyyyMM}-", orderDate.ToString("yyyyMM"), OrderRules.NumberDigits, cancellationToken);
        var order = OrderRules.FromQuote(quote, orderNo, orderDate, owner);
        order.CustomerPoNo = $"PO-{client.Code}-{orderDate:yyMMdd}";
        order.Status = "received";
        order.Note = note;
        order.CreatedAt = At(orderDate, 16);
        order.UpdatedAt = order.CreatedAt;
        db.ProjectOrders.Add(order);
        return order;
    }

    /// <summary>
    /// 主約（含稅，分配金額為含稅）：第一批出貨帶訂金與第一批到貨的 60%，第一批到貨與第二批到貨各拆到多張出貨單，
    /// 有一張改期作廢的出貨單；驗收款只出了 40%，保留款尚未分配。追加訂單（外加稅，分配金額為未稅）同樣一張出貨對兩期。
    /// 發票：訂金預開；第二批的發票作廢重開；最後一批出貨尚未開票，形成待開發票。
    /// </summary>
    private void AddShipmentsAndInvoices(Project project, ProjectOrder main, ProjectOrder extra)
    {
        const int deposit = 0, firstLot = 1, secondLot = 2, acceptance = 3;
        AddInvoice(project, main, T(-103), Allocated(main, (deposit, 1m)), "訂金 20%（簽約預開）");

        var first = AddShipment(project, main, T(-90), "delivered", 0, "第一批：交換器、防火牆與佈線材料", (deposit, 1m), (firstLot, 0.6m));
        AddInvoice(project, main, T(-88), Allocated(main, (firstLot, 0.6m)), $"第一批到貨 60%（{first.ShipmentNo}）");

        var second = AddShipment(project, main, T(-70), "delivered", 1, "第二批：第一批餘量與 A、B 棟無線基地台", (firstLot, 0.4m), (secondLot, 0.25m));
        var secondAmount = Allocated(main, (firstLot, 0.4m), (secondLot, 0.25m));
        AddInvoice(project, main, T(-68), secondAmount, $"第二批出貨（{second.ShipmentNo}）", voidReason: "買受人抬頭誤植，作廢重開");
        AddInvoice(project, main, T(-67), secondAmount, $"第二批出貨（{second.ShipmentNo}）重開");

        AddShipment(project, main, T(-62), "cancelled", 0, "原訂第三批：C 棟地坪未完工，改期出貨（本單作廢）", (secondLot, 0.35m));
        var third = AddShipment(project, main, T(-40), "delivered", 0, "第三批：C 棟基地台與 4K 攝影機", (secondLot, 0.5m));
        AddInvoice(project, main, T(-38), Allocated(main, (secondLot, 0.5m)), $"第三批出貨（{third.ShipmentNo}）");
        AddShipment(project, main, T(-12), "shipped", 1, "第四批：錄影主機與第二批餘量（尚未簽收）", (secondLot, 0.25m), (acceptance, 0.4m));

        const int signing = 0, completion = 1;
        var extraShipment = AddShipment(project, extra, T(-35), "delivered", 1, "追加：冷凍倉基地台與佈線", (signing, 1m), (completion, 0.5m));
        AddInvoice(project, extra, T(-34), Allocated(extra, (signing, 1m), (completion, 0.5m)), $"追加工程（{extraShipment.ShipmentNo}）");
        AddShipment(project, extra, T(-3), "shipped", 1, "追加：冷凍倉防凍外殼補件", (completion, 0.25m));
    }

    private static decimal Allocated(ProjectOrder order, params (int Term, decimal Ratio)[] parts) =>
        parts.Sum(part => Portion(order, part.Term, part.Ratio));

    private static decimal Portion(ProjectOrder order, int term, decimal ratio) =>
        QuoteCalculator.Round(order.PaymentSchedule.OrderBy(value => value.SortOrder).ElementAt(term).Amount * ratio, QuoteCalculator.Digits(order.Currency));

    private ProjectShipment AddShipment(Project project, ProjectOrder order, DateOnly shipDate, string status, int contactIndex, string note, params (int Term, decimal Ratio)[] parts)
    {
        var terms = order.PaymentSchedule.OrderBy(value => value.SortOrder).ToList();
        var serial = ++shipmentSerial;
        var shipment = new ProjectShipment
        {
            ProjectId = project.Id,
            OrderId = order.Id,
            ShipmentNo = $"SH-{shipDate:yyyyMMdd}-{serial}",
            ShipDate = shipDate,
            Status = status,
            ReceiverName = contacts[contactIndex].Name,
            DeliveryAddress = client.Address,
            TrackingNo = $"HCT{shipDate:yyMMdd}{serial:D4}",
            Note = note,
            Allocations = parts.Select(part => new ShipmentPaymentAllocation { OrderPaymentTermId = terms[part.Term].Id, Amount = Portion(order, part.Term, part.Ratio) }).ToList(),
            CreatedBy = owner,
            CreatedAt = At(shipDate, 10),
            UpdatedAt = At(shipDate, 10),
        };
        db.ProjectShipments.Add(shipment);
        return shipment;
    }

    /// <summary>發票金額與出貨金額同一換算口徑（<see cref="OrderRules.ShipmentAmounts"/>）：含稅訂單反推未稅，外加稅訂單加上稅額。</summary>
    private void AddInvoice(Project project, ProjectOrder order, DateOnly invoiceDate, decimal allocated, string note, string? voidReason = null)
    {
        var (net, total) = OrderRules.ShipmentAmounts(allocated, order.TaxIncluded, order.TaxType, order.TaxRate, order.Amount, order.Total, order.Currency);
        db.ProjectInvoices.Add(new ProjectInvoice
        {
            ProjectId = project.Id,
            OrderId = order.Id,
            InvoiceNo = $"{InvoicePrefix}{InvoiceBase + ++invoiceSerial:D8}",
            InvoiceDate = invoiceDate,
            BuyerName = client.InvoiceTitle ?? client.Name,
            SalesAmount = net,
            TaxAmount = total - net,
            TotalAmount = total,
            DueDate = invoiceDate.AddDays(45),
            Status = voidReason is null ? "issued" : "void",
            VoidedAt = voidReason is null ? null : At(invoiceDate.AddDays(1), 9),
            VoidReason = voidReason,
            Note = note,
            CreatedBy = users["finance"],
            CreatedAt = At(invoiceDate, 16),
            UpdatedAt = At(voidReason is null ? invoiceDate : invoiceDate.AddDays(1), voidReason is null ? 16 : 9),
        });
    }

    /// <summary>
    /// 三張保固書，期間有先後也有重疊（用來示範保固時間軸）：主約硬體 24 個月、追加工程 12 個月同日開始，
    /// 另有半年後才開始的攝影機延長保固與前兩張部分重疊。都在預計驗收之後才開始（尚未開始），所以專案維持執行中；
    /// 主約保固附與保留款同額的保固本票。保固書直接掛在專案下，不填訂單。
    /// </summary>
    private async Task AddWarrantiesAsync(Project project, ProjectOrder main, CancellationToken cancellationToken)
    {
        var start = T(30);
        var retention = main.PaymentSchedule.OrderBy(value => value.SortOrder).Last().Amount;
        (string Subject, DateOnly Start, int Months, decimal? Note, string Terms)[] rows =
        [
            ("網路骨幹、無線網路與監控設備", start, 24, retention, "硬體保固 24 個月，故障 4 小時內回應、次工作日到場。"),
            ("冷凍倉儲區無線網路設備", start, 12, null, "硬體保固 12 個月，另含每半年防凍檢查。"),
            ("4K 攝影機與錄影主機延長保固", start.AddMonths(6), 12, null, "原廠保固屆滿後的延長保固，與主約保固重疊期間以較早到期者先行處理。"),
        ];
        foreach (var row in rows)
        {
            db.ProjectWarranties.Add(new ProjectWarranty
            {
                ProjectId = project.Id,
                WarrantyNo = await numbers.NextAsync(companyId, "warranty", $"W{today:yyyyMM}-", today.ToString("yyyyMM"), WarrantyRules.NumberDigits, cancellationToken),
                Subject = row.Subject,
                StartDate = row.Start,
                EndDate = row.Start.AddMonths(row.Months).AddDays(-1),
                Terms = row.Terms,
                HasPromissoryNote = row.Note is not null,
                PromissoryNoteAmount = row.Note,
                CreatedBy = owner,
                CreatedAt = At(today, 9),
                UpdatedAt = At(today, 9),
            });
        }
    }

    /// <summary>實際成本：材料、外包、差旅與其他四類，含進項稅與免稅項目；合計刻意略高於報價的預估成本，可看到超支提醒。</summary>
    private void AddExpenses(Project project)
    {
        (int Day, string Category, string? Vendor, string Description, decimal Amount, bool Taxed, string? InvoiceNo, string? Note)[] rows =
        [
            (-100, "material", "宏達網通股份有限公司", "PoE 網路交換器 48 埠 ×6", 156_000, true, "MN-30521146", null),
            (-100, "material", "宏達網通股份有限公司", "次世代防火牆 ×2（雙機備援）", 98_000, true, "MN-30521147", null),
            (-95, "material", "鼎新線材行", "Cat.6 線材、資訊插座與機櫃配件", 112_000, true, "KP-71260033", "主約 320 點用料"),
            (-92, "other", "國泰產物保險", "工程綜合保險（施工期間）", 15_000, false, null, "保險費免營業稅"),
            (-90, "travel", null, "第一批安裝：台北—台中高鐵與住宿（3 人 2 晚）", 18_600, false, null, null),
            (-88, "subcontract", "立順工程行", "第一階段佈線施工（A、B 棟）", 96_000, true, "QT-55018820", null),
            (-75, "material", "宏達網通股份有限公司", "企業級無線基地台 ×40", 248_000, true, "MN-30588410", null),
            (-70, "other", "新竹貨運", "第一、二批設備運費", 8_500, true, "HC-10233871", null),
            (-66, "subcontract", "立順工程行", "第二階段佈線施工（C 棟、冷凍倉）", 85_000, true, "QT-55019102", "含冷凍倉追加 60 點"),
            (-64, "subcontract", "大鵬機械租賃", "高空作業車租賃 12 天", 36_000, true, "DP-88120456", "高架倉儲區施工"),
            (-60, "material", "安視科技股份有限公司", "4K 網路攝影機 ×48、32 路錄影主機 ×2", 302_400, true, "AS-40019937", null),
            (-45, "material", "宏達網通股份有限公司", "耐低溫無線基地台 ×12（追加工程）", 74_400, true, "MN-30612055", null),
            (-40, "travel", null, "第三批安裝差旅", 12_400, false, null, null),
            (-20, "material", "鼎新線材行", "冷凍倉防凍佈線耗材", 9_800, true, "KP-71260418", "原報價未列，現場追加"),
        ];
        foreach (var row in rows)
        {
            var date = T(row.Day);
            var tax = row.Taxed ? QuoteCalculator.Round(row.Amount * setting.DefaultTaxRate / 100m, 0) : 0m;
            db.ProjectExpenses.Add(new ProjectExpense
            {
                ProjectId = project.Id,
                Category = row.Category,
                ExpenseDate = date,
                VendorName = row.Vendor,
                Description = row.Description,
                Amount = row.Amount,
                TaxAmount = tax,
                TotalAmount = row.Amount + tax,
                InvoiceNo = row.InvoiceNo,
                Note = row.Note,
                CreatedBy = row.Category == "travel" ? owner : users["finance"],
                CreatedAt = At(date, 17),
                UpdatedAt = At(date, 17),
            });
        }
    }

    /// <summary>跟進紀錄：前四筆的約定都已由下一筆完成；最後兩筆是待處理（一筆逾期、一筆兩天後），都有約定時間。</summary>
    private void AddFollowUps(Project project)
    {
        (int Day, int Hour, int Minute, string By, string Type, int Contact, string Summary, string Content, int? NextDay, TimeOnly? NextTime)[] rows =
        [
            (-148, 10, 0, "david", FollowUpTypes.Visit, 0, "提供智慧化建置規劃", "現場勘查三棟倉庫：需要網路骨幹、無線覆蓋與監控；客戶要求分批進場，不能影響出貨。", -140, null),
            (-129, 15, 0, "david", FollowUpTypes.Email, 0, "確認 R0 報價內容", "寄送初版報價 R0（含稅），付款分三期。", -122, new TimeOnly(14, 0)),
            (-116, 14, 0, "manager", FollowUpTypes.Meeting, 0, "寄送 R1 含稅報價", "主管陪同議價：客戶要求含稅總價 190 萬；同意改為五期付款，保留 5% 保固保留款。", -114, null),
            (-62, 16, 0, "david", FollowUpTypes.Call, 0, "第三批改期出貨", "C 棟地坪未完工，原訂第三批作廢，兩週後重新出貨。", null, null),
            (-56, 11, 0, "david", FollowUpTypes.Call, 1, "提供冷凍倉追加報價", "客戶新增冷凍倉儲區，需要耐低溫基地台與佈線，另立追加訂單。", -54, new TimeOnly(10, 0)),
            (-7, 10, 30, "david", FollowUpTypes.Email, 1, "確認年度維護合約採購進度", "寄送第一年維護合約報價，客戶採購評估中。", -1, new TimeOnly(14, 0)),
            (-3, 9, 30, "david", FollowUpTypes.Visit, 0, "第四批到貨驗收前會勘", "第四批錄影主機已出貨，約定驗收前現場會勘，並確認保留款與保固本票。", 2, new TimeOnly(10, 30)),
        ];
        var created = new List<ProjectFollowUp>();
        foreach (var row in rows)
        {
            var at = At(T(row.Day), row.Hour, row.Minute);
            var contact = contacts[row.Contact];
            created.Add(new ProjectFollowUp
            {
                ProjectId = project.Id,
                Type = row.Type,
                ContactId = contact.Id,
                ContactName = contact.Name,
                Summary = row.Summary,
                Content = row.Content,
                NextFollowUpOn = row.NextDay is int next ? T(next) : null,
                NextFollowUpTime = row.NextDay is null ? null : row.NextTime,
                // 最後兩筆約在今天前後，維持待處理；其餘有約定的，視為下一筆紀錄時已完成。
                Status = row.NextDay is int day && day >= -1 ? FollowUpStatuses.Pending : FollowUpStatuses.Done,
                CreatedBy = users[row.By],
                CreatedAt = at,
                UpdatedAt = at,
            });
        }
        for (var index = 0; index < created.Count; index++)
        {
            var row = created[index];
            if (row.NextFollowUpOn is not null && row.Status == FollowUpStatuses.Done && index + 1 < created.Count)
            {
                row.CompletedAt = created[index + 1].CreatedAt;
                row.CompletedBy = created[index + 1].CreatedBy;
            }
            db.ProjectFollowUps.Add(row);
        }
        project.LastFollowUpAt = created[^1].CreatedAt;
        project.NextFollowUpOn = created.Where(value => value.Status == FollowUpStatuses.Pending).Min(value => value.NextFollowUpOn);
    }

    private void ChangeStatus(Project project, string status, string? reason, DateTimeOffset at)
    {
        db.ProjectStatusHistories.Add(new ProjectStatusHistory { ProjectId = project.Id, FromStatus = project.Status, ToStatus = status, Reason = reason, ChangedBy = owner, ChangedAt = at });
        project.Status = status;
        project.UpdatedBy = owner;
        project.UpdatedAt = at;
    }

    private DateOnly T(int days) => today.AddDays(days);

    private static DateTimeOffset At(DateOnly date, int hour, int minute = 0) => new(date.ToDateTime(new TimeOnly(hour, minute)), BusinessTime.Offset);
}
