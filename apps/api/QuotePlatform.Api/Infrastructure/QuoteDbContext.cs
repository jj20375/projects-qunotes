using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace QuotePlatform.Api.Infrastructure;

/// <summary>
/// 共用資料庫 <c>quote_platform</c> 的 EF Core context。
/// </summary>
/// <remarks>
/// 所有 <see cref="ICompanyOwned"/> entity 都套用 Global Query Filter：<c>CompanyId == 目前 JWT 的 company_id</c>；
/// 沒有公司範圍（未登入、platform scope）時查不到任何公司資料，必須明確使用 <c>IgnoreQueryFilters()</c>。
/// 寫入時由 <see cref="EnforceCompanyOwnership"/> 填入或檢查 CompanyId，前端傳入的值不會被信任。
/// </remarks>
public sealed class QuoteDbContext(DbContextOptions<QuoteDbContext> options, CompanyContext? companyContext = null) : DbContext(options)
{
    private static readonly MethodInfo ApplyCompanyFilterMethod =
        typeof(QuoteDbContext).GetMethod(nameof(ApplyCompanyFilter), BindingFlags.NonPublic | BindingFlags.Instance)!;

    public DbSet<User> Users => Set<User>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<CompanySetting> CompanySettings => Set<CompanySetting>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<DepartmentClosure> DepartmentClosures => Set<DepartmentClosure>();
    public DbSet<CompanyMembership> CompanyMemberships => Set<CompanyMembership>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserPermission> UserPermissions => Set<UserPermission>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Client> Clients => Set<Client>();
    public DbSet<ClientContact> ClientContacts => Set<ClientContact>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();
    public DbSet<ProjectStatusHistory> ProjectStatusHistories => Set<ProjectStatusHistory>();
    public DbSet<NumberSequence> NumberSequences => Set<NumberSequence>();
    public DbSet<Quote> Quotes => Set<Quote>();
    public DbSet<QuoteItem> QuoteItems => Set<QuoteItem>();
    public DbSet<QuotePaymentTerm> QuotePaymentTerms => Set<QuotePaymentTerm>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ImportJob> ImportJobs => Set<ImportJob>();
    public DbSet<ImportMappingProfile> ImportMappingProfiles => Set<ImportMappingProfile>();
    public DbSet<FileObject> Files => Set<FileObject>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<ProjectOrder> ProjectOrders => Set<ProjectOrder>();
    public DbSet<ProjectShipment> ProjectShipments => Set<ProjectShipment>();
    public DbSet<ProjectWarranty> ProjectWarranties => Set<ProjectWarranty>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<OrderPaymentTerm> OrderPaymentTerms => Set<OrderPaymentTerm>();
    public DbSet<ShipmentPaymentAllocation> ShipmentPaymentAllocations => Set<ShipmentPaymentAllocation>();
    public DbSet<ProjectInvoice> ProjectInvoices => Set<ProjectInvoice>();
    public DbSet<ProjectFollowUp> ProjectFollowUps => Set<ProjectFollowUp>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<OfficeRoom> OfficeRooms => Set<OfficeRoom>();
    public DbSet<OfficeProfile> OfficeProfiles => Set<OfficeProfile>();
    public DbSet<SalesTarget> SalesTargets => Set<SalesTarget>();
    public DbSet<ProjectExpense> ProjectExpenses => Set<ProjectExpense>();
    public DbSet<QuoteShareLink> QuoteShareLinks => Set<QuoteShareLink>();

    /// <summary>Global Query Filter 參考的公司；EF Core 每次查詢都會重新讀取這個屬性。</summary>
    public Guid? CurrentCompanyId => companyContext?.CompanyId;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("users");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Account).HasMaxLength(100).IsRequired();
            entity.Property(value => value.Email).HasMaxLength(200);
            entity.Property(value => value.DisplayName).HasMaxLength(100).IsRequired();
            entity.Property(value => value.PasswordHash).HasMaxLength(500).IsRequired();
            entity.Property(value => value.Status).HasMaxLength(20).IsRequired();
            entity.HasIndex(value => value.Account).IsUnique();
            entity.HasIndex(value => value.Email);
            entity.HasOne(value => value.SystemRole).WithMany().HasForeignKey(value => value.SystemRoleId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<RefreshToken>(entity =>
        {
            entity.ToTable("refresh_tokens");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.TokenHash).HasMaxLength(64).IsFixedLength().IsRequired();
            entity.Property(value => value.CreatedIp).HasMaxLength(64);
            entity.Property(value => value.UserAgent).HasMaxLength(500);
            entity.HasIndex(value => value.TokenHash).IsUnique();
            entity.HasIndex(value => new { value.UserId, value.ExpiresAt });
            entity.HasOne<User>().WithMany().HasForeignKey(value => value.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Company>(entity =>
        {
            entity.ToTable("companies");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Name).HasMaxLength(200).IsRequired();
            entity.Property(value => value.Slug).HasMaxLength(100).IsRequired();
            entity.Property(value => value.TaxId).HasMaxLength(20);
            entity.Property(value => value.Phone).HasMaxLength(50);
            entity.Property(value => value.Address).HasMaxLength(500);
            entity.Property(value => value.EnglishName).HasMaxLength(200);
            entity.Property(value => value.Status).HasMaxLength(20).IsRequired();
            entity.HasIndex(value => value.Slug).IsUnique();
            entity.HasIndex(value => value.RootAdminMembershipId).IsUnique();
            entity.HasOne<CompanyMembership>().WithOne().HasForeignKey<Company>(value => value.RootAdminMembershipId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CompanySetting>(entity =>
        {
            entity.ToTable("company_settings");
            entity.HasKey(value => value.CompanyId);
            entity.Property(value => value.DefaultTaxRate).HasPrecision(5, 2);
            entity.Property(value => value.DefaultCurrency).HasMaxLength(3).IsFixedLength();
            entity.Property(value => value.PdfHeaderJson).HasColumnType("longtext");
            entity.Property(value => value.QuoteNumberPattern).HasMaxLength(40).IsRequired().HasDefaultValue(DocumentNumberPattern.DefaultQuote);
            entity.HasOne<Company>().WithOne().HasForeignKey<CompanySetting>(value => value.CompanyId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Department>(entity =>
        {
            entity.ToTable("departments");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Code).HasMaxLength(50);
            entity.Property(value => value.Name).HasMaxLength(100).IsRequired();
            entity.HasIndex(value => new { value.CompanyId, value.Code }).IsUnique();
            entity.HasIndex(value => new { value.CompanyId, value.ParentId });
            entity.HasOne<Company>().WithMany().HasForeignKey(value => value.CompanyId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Department>().WithMany().HasForeignKey(value => value.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DepartmentClosure>(entity =>
        {
            entity.ToTable("department_closure");
            entity.HasKey(value => new { value.AncestorId, value.DescendantId });
            entity.HasIndex(value => new { value.AncestorId, value.Depth });
            entity.HasIndex(value => new { value.DescendantId, value.Depth });
            entity.HasOne<Department>().WithMany().HasForeignKey(value => value.AncestorId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Department>().WithMany().HasForeignKey(value => value.DescendantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CompanyMembership>(entity =>
        {
            entity.ToTable("company_memberships");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.DataScopeOverride).HasMaxLength(20);
            entity.HasIndex(value => new { value.CompanyId, value.UserId }).IsUnique();
            entity.HasIndex(value => new { value.CompanyId, value.DepartmentId });
            entity.HasOne<Company>().WithMany().HasForeignKey(value => value.CompanyId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(value => value.User).WithMany().HasForeignKey(value => value.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Department>().WithMany().HasForeignKey(value => value.DepartmentId).OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(value => value.Role).WithMany().HasForeignKey(value => value.RoleId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Role>(entity =>
        {
            entity.ToTable("roles");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Scope).HasMaxLength(20).IsRequired();
            entity.Property(value => value.Code).HasMaxLength(100).IsRequired();
            entity.Property(value => value.Name).HasMaxLength(100).IsRequired();
            entity.Property(value => value.DataScope).HasMaxLength(20).IsRequired();
            // CompanyId 為 NULL 的系統角色不受 unique 約束，代碼唯一由 Seeder 與 RoleService 保證。
            entity.HasIndex(value => new { value.CompanyId, value.Code }).IsUnique();
            entity.HasOne<Company>().WithMany().HasForeignKey(value => value.CompanyId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Permission>(entity =>
        {
            entity.ToTable("permissions");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Code).HasMaxLength(100).IsRequired();
            entity.Property(value => value.Name).HasMaxLength(100).IsRequired();
            entity.Property(value => value.Description).HasMaxLength(500);
            entity.Property(value => value.Scope).HasMaxLength(20).IsRequired();
            entity.Property(value => value.RoutePath).HasMaxLength(200);
            entity.Property(value => value.SubFeaturesJson).HasColumnType("longtext");
            entity.HasIndex(value => value.Code).IsUnique();
            entity.HasOne<Permission>().WithMany().HasForeignKey(value => value.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RolePermission>(entity =>
        {
            entity.ToTable("role_permissions");
            entity.HasKey(value => new { value.RoleId, value.PermissionId });
            entity.Property(value => value.OptionsJson).HasColumnType("longtext");
            entity.HasOne<Role>().WithMany().HasForeignKey(value => value.RoleId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(value => value.Permission).WithMany().HasForeignKey(value => value.PermissionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserPermission>(entity =>
        {
            entity.ToTable("user_permissions");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Effect).HasMaxLength(10).IsRequired();
            entity.Property(value => value.OptionsJson).HasColumnType("longtext");
            entity.Property(value => value.Reason).HasMaxLength(500);
            entity.HasIndex(value => new { value.CompanyId, value.UserId, value.PermissionId, value.Effect }).IsUnique();
            entity.HasOne<Company>().WithMany().HasForeignKey(value => value.CompanyId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<User>().WithMany().HasForeignKey(value => value.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(value => value.Permission).WithMany().HasForeignKey(value => value.PermissionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.ToTable("audit_logs");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.EntityType).HasMaxLength(50).IsRequired();
            entity.Property(value => value.Action).HasMaxLength(100).IsRequired();
            entity.Property(value => value.BeforeJson).HasColumnType("longtext");
            entity.Property(value => value.AfterJson).HasColumnType("longtext");
            entity.Property(value => value.Ip).HasMaxLength(64);
            entity.HasIndex(value => new { value.CompanyId, value.EntityType, value.EntityId });
            entity.HasIndex(value => new { value.CompanyId, value.CreatedAt });
            entity.HasIndex(value => value.ActorUserId);
        });

        ConfigureBusiness(modelBuilder);
        ConfigureQuotes(modelBuilder);
        ConfigureDocuments(modelBuilder);
        ConfigureOffice(modelBuilder);
        ConfigureFollowUps(modelBuilder);
        ConfigureNotifications(modelBuilder);
        ConfigureSalesTargets(modelBuilder);
        ConfigureExpenses(modelBuilder);
        ConfigureQuoteShareLinks(modelBuilder);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(value => typeof(ICompanyOwned).IsAssignableFrom(value.ClrType)))
        {
            var method = typeof(ISoftDelete).IsAssignableFrom(entityType.ClrType) ? ApplySoftDeleteCompanyFilterMethod : ApplyCompanyFilterMethod;
            method.MakeGenericMethod(entityType.ClrType).Invoke(this, [modelBuilder]);
        }
    }

    private static readonly MethodInfo ApplySoftDeleteCompanyFilterMethod =
        typeof(QuoteDbContext).GetMethod(nameof(ApplySoftDeleteCompanyFilter), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private void ApplyCompanyFilter<TEntity>(ModelBuilder modelBuilder) where TEntity : class, ICompanyOwned =>
        modelBuilder.Entity<TEntity>().HasQueryFilter(value => value.CompanyId == CurrentCompanyId);

    /// <summary>EF Core 每個 entity 只能有一個 query filter，軟刪除條件必須與公司條件合併。</summary>
    private void ApplySoftDeleteCompanyFilter<TEntity>(ModelBuilder modelBuilder) where TEntity : class, ICompanyOwned, ISoftDelete =>
        modelBuilder.Entity<TEntity>().HasQueryFilter(value => value.CompanyId == CurrentCompanyId && !value.IsDeleted);

    /// <summary>第四階段：檔案、附件、訂單、保固與發票。</summary>
    private static void ConfigureDocuments(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FileObject>(entity =>
        {
            entity.ToTable("files");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.StorageKey).HasMaxLength(500).IsRequired();
            entity.Property(value => value.OriginalName).HasMaxLength(255).IsRequired();
            entity.Property(value => value.ContentType).HasMaxLength(150).IsRequired();
            entity.Property(value => value.Sha256).HasMaxLength(64).IsFixedLength();
            entity.Property(value => value.Status).HasMaxLength(20).IsRequired();
            entity.HasIndex(value => value.StorageKey).IsUnique();
            entity.HasIndex(value => new { value.CompanyId, value.Status });
            entity.HasOne<Company>().WithMany().HasForeignKey(value => value.CompanyId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Attachment>(entity =>
        {
            entity.ToTable("attachments");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.OwnerType).HasMaxLength(20).IsRequired();
            entity.Property(value => value.Category).HasMaxLength(50);
            entity.Property(value => value.Note).HasMaxLength(500);
            entity.HasIndex(value => new { value.CompanyId, value.OwnerType, value.OwnerId });
            entity.HasOne(value => value.File).WithMany().HasForeignKey(value => value.FileId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProjectOrder>(entity =>
        {
            entity.ToTable("project_orders", table => table.HasComment("客戶訂單；由定案報價產生並完整複製報價快照，明細與付款條件鎖定"));
            entity.HasKey(value => value.Id);
            entity.Property(value => value.OrderNo).HasMaxLength(100).IsRequired().HasComment("訂單編號；系統取號 O{年月}-{4 碼}");
            entity.Property(value => value.CustomerPoNo).HasMaxLength(100).HasComment("客戶採購單（PO）號碼，選填");
            entity.Property(value => value.ActiveQuoteId).HasComment("未取消時等於 QuoteId、取消時為 NULL；唯一索引確保一份報價同時只有一張有效訂單");
            entity.Property(value => value.QuoteNo).HasMaxLength(50).IsRequired().HasDefaultValue(string.Empty).HasComment("來源報價單號（快照）");
            entity.Property(value => value.QuoteRevisionNo).HasComment("來源報價版次（快照）");
            entity.Property(value => value.OrderDate).HasComment("訂單日期");
            entity.Property(value => value.Title).HasMaxLength(200).HasComment("案名（報價快照）");
            entity.Property(value => value.ClientName).HasMaxLength(200).IsRequired().HasDefaultValue(string.Empty).HasComment("客戶名稱（報價快照）");
            entity.Property(value => value.ClientTaxId).HasMaxLength(20).HasComment("客戶統一編號（報價快照）");
            entity.Property(value => value.ClientAddress).HasMaxLength(500).HasComment("客戶地址（報價快照）");
            entity.Property(value => value.ContactName).HasMaxLength(100).HasComment("聯絡人（報價快照）");
            entity.Property(value => value.ContactPhone).HasMaxLength(50).HasComment("聯絡電話（報價快照）");
            entity.Property(value => value.ContactEmail).HasMaxLength(200).HasComment("聯絡 Email（報價快照）");
            entity.Property(value => value.Currency).HasMaxLength(3).IsFixedLength().IsRequired().HasDefaultValue("TWD").HasComment("幣別（報價快照）");
            entity.Property(value => value.TaxType).HasMaxLength(10).IsRequired().HasDefaultValue(QuoteTaxTypes.Taxable).HasComment("稅別 taxable / zero / exempt（報價快照）");
            entity.Property(value => value.TaxIncluded).HasComment("單價是否含稅（報價快照）；決定付款條件金額基準");
            entity.Property(value => value.TaxRate).HasPrecision(5, 2).HasComment("營業稅率百分比（報價快照）");
            entity.Property(value => value.Subtotal).HasPrecision(18, 2).HasComment("明細小計（報價快照）");
            entity.Property(value => value.DiscountType).HasMaxLength(10).IsRequired().HasDefaultValue(QuoteDiscountTypes.None).HasComment("整單折扣方式 none / percent / amount（報價快照）");
            entity.Property(value => value.DiscountValue).HasPrecision(18, 4).HasComment("整單折扣數值（報價快照）");
            entity.Property(value => value.DiscountAmount).HasPrecision(18, 2).HasComment("整單折扣金額（報價快照）");
            entity.Property(value => value.Amount).HasPrecision(18, 2).HasComment("未稅訂單總額");
            entity.Property(value => value.TaxAmount).HasPrecision(18, 2).HasComment("營業稅總額");
            entity.Property(value => value.Total).HasPrecision(18, 2).HasComment("含稅訂單總額");
            entity.Property(value => value.PaymentBase).HasPrecision(18, 2).HasComment("付款條件各期金額加總的基準（含稅報價為含稅總額，否則為未稅總額）");
            entity.Property(value => value.Terms).HasColumnType("text").HasComment("備註條款（報價快照，一條一行）");
            entity.Property(value => value.Status).HasMaxLength(20).IsRequired().HasComment("訂單狀態 received / in_progress / delivered / cancelled");
            entity.Property(value => value.Note).HasColumnType("text").HasComment("備註");
            entity.HasIndex(value => new { value.CompanyId, value.ProjectId });
            entity.HasIndex(value => new { value.CompanyId, value.OrderDate });
            entity.HasIndex(value => new { value.CompanyId, value.ActiveQuoteId }).IsUnique();
            entity.HasOne<Project>().WithMany().HasForeignKey(value => value.ProjectId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Quote>().WithMany().HasForeignKey(value => value.QuoteId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<OrderItem>(entity =>
        {
            entity.ToTable("order_items", table => table.HasComment("訂單明細；自報價明細複製，建立後鎖定"));
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Id).HasComment("明細識別碼");
            entity.Property(value => value.CompanyId).HasComment("所屬公司識別碼");
            entity.Property(value => value.OrderId).HasComment("所屬訂單識別碼");
            entity.Property(value => value.SortOrder).HasComment("排列順序");
            entity.Property(value => value.LineType).HasMaxLength(10).IsRequired().HasComment("明細列類型 item / section / note");
            entity.Property(value => value.ProductId).HasComment("關聯品項主檔識別碼");
            entity.Property(value => value.ItemCode).HasMaxLength(50).HasComment("品號");
            entity.Property(value => value.Name).HasMaxLength(500).IsRequired().HasComment("品名或分組標題");
            entity.Property(value => value.Spec).HasColumnType("text").HasComment("規格");
            entity.Property(value => value.Unit).HasMaxLength(20).HasComment("單位");
            entity.Property(value => value.Quantity).HasPrecision(18, 4).HasComment("數量");
            entity.Property(value => value.UnitPrice).HasPrecision(18, 4).HasComment("單價");
            entity.Property(value => value.DiscountRate).HasPrecision(5, 2).HasComment("單列折扣百分比");
            entity.Property(value => value.Amount).HasPrecision(18, 2).HasComment("單列金額");
            entity.Property(value => value.UnitCost).HasPrecision(18, 4).HasComment("單位成本（需 view_cost 才看得到）");
            entity.Property(value => value.Remark).HasMaxLength(500).HasComment("單列備註");
            entity.HasIndex(value => new { value.CompanyId, value.OrderId, value.SortOrder });
            entity.HasOne<ProjectOrder>().WithMany(value => value.Items).HasForeignKey(value => value.OrderId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Product>().WithMany().HasForeignKey(value => value.ProductId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<OrderPaymentTerm>(entity =>
        {
            entity.ToTable("order_payment_terms", table => table.HasComment("訂單付款條件分期；自報價分期複製並鎖定，出貨單依此分配金額"));
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Id).HasComment("分期識別碼");
            entity.Property(value => value.CompanyId).HasComment("所屬公司識別碼");
            entity.Property(value => value.OrderId).HasComment("所屬訂單識別碼");
            entity.Property(value => value.SortOrder).HasComment("排列順序");
            entity.Property(value => value.Description).HasMaxLength(200).IsRequired().HasComment("款項說明（如訂金、第一批到貨、驗收後）");
            entity.Property(value => value.InputMode).HasMaxLength(10).IsRequired().HasComment("輸入方式：percent 比例、amount 金額");
            entity.Property(value => value.Percent).HasPrecision(7, 4).HasComment("比例（百分比）；僅比例輸入時有值");
            entity.Property(value => value.Amount).HasPrecision(18, 2).HasComment("該期金額；出貨單分配合計不可超過此金額");
            entity.Property(value => value.DeliveryTerms).HasMaxLength(500).HasComment("該期對應的交貨條件");
            entity.HasIndex(value => new { value.CompanyId, value.OrderId, value.SortOrder });
            entity.HasOne<ProjectOrder>().WithMany(value => value.PaymentSchedule).HasForeignKey(value => value.OrderId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ShipmentPaymentAllocation>(entity =>
        {
            entity.ToTable("shipment_payment_allocations", table => table.HasComment("出貨單對訂單付款條件的金額分配（多對多）"));
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Id).HasComment("分配識別碼");
            entity.Property(value => value.CompanyId).HasComment("所屬公司識別碼");
            entity.Property(value => value.ShipmentId).HasComment("所屬出貨單識別碼");
            entity.Property(value => value.OrderPaymentTermId).HasComment("分配到的訂單付款條件識別碼");
            entity.Property(value => value.Amount).HasPrecision(18, 2).HasComment("分配金額（大於 0，基準與付款條件相同）");
            entity.HasIndex(value => new { value.CompanyId, value.OrderPaymentTermId });
            entity.HasIndex(value => new { value.ShipmentId, value.OrderPaymentTermId }).IsUnique();
            entity.HasOne<ProjectShipment>().WithMany(value => value.Allocations).HasForeignKey(value => value.ShipmentId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<OrderPaymentTerm>().WithMany().HasForeignKey(value => value.OrderPaymentTermId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProjectShipment>(entity =>
        {
            entity.ToTable("project_shipments");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.ShipmentNo).HasMaxLength(100).IsRequired();
            entity.Property(value => value.Status).HasMaxLength(20).IsRequired();
            entity.Property(value => value.ReceiverName).HasMaxLength(100);
            entity.Property(value => value.DeliveryAddress).HasMaxLength(300);
            entity.Property(value => value.TrackingNo).HasMaxLength(100);
            entity.Property(value => value.Note).HasColumnType("text");
            entity.HasIndex(value => new { value.CompanyId, value.ProjectId });
            entity.HasIndex(value => new { value.CompanyId, value.OrderId });
            entity.HasOne<Project>().WithMany().HasForeignKey(value => value.ProjectId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ProjectOrder>().WithMany().HasForeignKey(value => value.OrderId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProjectWarranty>(entity =>
        {
            entity.ToTable("project_warranties");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.WarrantyNo).HasMaxLength(100).IsRequired();
            entity.Property(value => value.Subject).HasMaxLength(200).IsRequired();
            entity.Property(value => value.HasPromissoryNote).HasDefaultValue(false).HasComment("是否附銀行本票（保固保證本票），保固結束後要向客戶取回");
            entity.Property(value => value.PromissoryNoteAmount).HasPrecision(18, 2).HasComment("本票金額（選填）");
            entity.Property(value => value.PromissoryNoteReturnedOn).HasComment("本票取回日期（台灣日期）；NULL 表示尚未取回");
            entity.Property(value => value.PromissoryNoteReturnedBy).HasComment("登記本票取回的使用者識別碼");
            entity.Property(value => value.Terms).HasColumnType("text");
            entity.Property(value => value.Note).HasColumnType("text");
            entity.HasIndex(value => new { value.CompanyId, value.ProjectId });
            entity.HasIndex(value => new { value.CompanyId, value.EndDate });
            entity.HasOne<Project>().WithMany().HasForeignKey(value => value.ProjectId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ProjectOrder>().WithMany().HasForeignKey(value => value.OrderId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ProjectInvoice>(entity =>
        {
            entity.ToTable("project_invoices");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.InvoiceNo).HasMaxLength(20).IsRequired();
            entity.Property(value => value.InvoiceType).HasMaxLength(20).IsRequired();
            entity.Property(value => value.BuyerName).HasMaxLength(200);
            entity.Property(value => value.BuyerTaxId).HasMaxLength(20);
            entity.Property(value => value.SalesAmount).HasPrecision(18, 2);
            entity.Property(value => value.TaxAmount).HasPrecision(18, 2);
            entity.Property(value => value.TotalAmount).HasPrecision(18, 2);
            entity.Property(value => value.Status).HasMaxLength(20).IsRequired();
            entity.Property(value => value.PaymentStatus).HasMaxLength(20).IsRequired();
            entity.Property(value => value.PaidAmount).HasPrecision(18, 2);
            entity.Property(value => value.VoidReason).HasMaxLength(500);
            entity.Property(value => value.Note).HasColumnType("text");
            entity.HasIndex(value => new { value.CompanyId, value.InvoiceNo }).IsUnique();
            entity.HasIndex(value => new { value.CompanyId, value.ProjectId });
            entity.HasIndex(value => new { value.CompanyId, value.InvoiceDate });
            entity.HasIndex(value => new { value.CompanyId, value.PaymentStatus, value.DueDate });
            entity.HasOne<Project>().WithMany().HasForeignKey(value => value.ProjectId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ProjectOrder>().WithMany().HasForeignKey(value => value.OrderId).OnDelete(DeleteBehavior.SetNull);
        });
    }

    /// <summary>部門虛擬辦公室：房間設定與成員個人設定；走動、聊天等即時狀態只存在記憶體。</summary>
    private static void ConfigureOffice(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OfficeRoom>(entity =>
        {
            entity.ToTable("office_rooms", table => table.HasComment("部門虛擬辦公室房間設定檔"));
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Id).HasComment("房間設定唯一識別碼");
            entity.Property(value => value.CompanyId).HasComment("所屬公司識別碼");
            entity.Property(value => value.DepartmentId).HasComment("所屬部門識別碼（一個部門一間辦公室）");
            entity.Property(value => value.Theme).HasMaxLength(20).IsRequired().HasDefaultValue("wood").HasComment("地圖主題（wood / carpet / dark / park / space）");
            entity.Property(value => value.CreatedAt).HasComment("建立時間戳記（UTC）");
            entity.Property(value => value.UpdatedAt).HasComment("最後更新時間戳記（UTC）");
            entity.HasIndex(value => new { value.CompanyId, value.DepartmentId }).IsUnique();
            entity.HasOne<Company>().WithMany().HasForeignKey(value => value.CompanyId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Department>().WithMany().HasForeignKey(value => value.DepartmentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OfficeProfile>(entity =>
        {
            entity.ToTable("office_profiles", table =>
            {
                table.HasComment("成員虛擬辦公室個人設定檔");
                table.HasCheckConstraint("CK_office_profiles_Status", "Status IN ('available', 'busy', 'meeting', 'break', 'away')");
            });
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Id).HasComment("個人設定唯一識別碼");
            entity.Property(value => value.CompanyId).HasComment("所屬公司識別碼");
            entity.Property(value => value.MembershipId).HasComment("所屬成員身分識別碼");
            entity.Property(value => value.AvatarKey).HasMaxLength(20).HasComment("角色外觀鍵；NULL 表示依使用者雜湊的預設角色");
            entity.Property(value => value.Status).HasMaxLength(20).IsRequired().HasDefaultValue("available").HasComment("手動狀態（available / busy / meeting / break / away）");
            entity.Property(value => value.StatusText).HasMaxLength(40).HasComment("自訂狀態文字");
            entity.Property(value => value.LastSeenAt).HasComment("最後在線時間（UTC）");
            entity.Property(value => value.UpdatedAt).HasComment("最後更新時間戳記（UTC）");
            entity.HasIndex(value => value.MembershipId).IsUnique();
            entity.HasIndex(value => value.CompanyId);
            entity.HasOne<Company>().WithMany().HasForeignKey(value => value.CompanyId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<CompanyMembership>().WithMany().HasForeignKey(value => value.MembershipId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>專案跟進紀錄。</summary>
    private static void ConfigureFollowUps(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ProjectFollowUp>(entity =>
        {
            entity.ToTable("project_followups", table =>
            {
                table.HasComment("專案跟進紀錄（與客戶約定的電話、拜訪、會議等事項與約定日期）");
                table.HasCheckConstraint("CK_project_followups_Type", "Type IN ('call', 'visit', 'meeting', 'email', 'message', 'other')");
                table.HasCheckConstraint("CK_project_followups_Status", "Status IN ('pending', 'done')");
            });
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Id).HasComment("跟進紀錄唯一識別碼");
            entity.Property(value => value.CompanyId).HasComment("所屬公司識別碼");
            entity.Property(value => value.ProjectId).HasComment("所屬專案識別碼");
            entity.Property(value => value.Type).HasMaxLength(20).IsRequired().HasComment("類型（call / visit / meeting / email / message / other）");
            entity.Property(value => value.ContactId).HasComment("對象聯絡人識別碼；聯絡人刪除時設為 NULL");
            entity.Property(value => value.ContactName).HasMaxLength(100).HasComment("對象姓名快照");
            entity.Property(value => value.Summary).HasMaxLength(200).IsRequired().HasComment("主旨：約好要做的事");
            entity.Property(value => value.Content).HasColumnType("text").HasComment("內容");
            entity.Property(value => value.NextFollowUpOn).HasComment("約定日期（台灣日期）；沒有日期的紀錄只是單純記錄");
            entity.Property(value => value.NextFollowUpTime).HasColumnType("time").HasComment("約定時間（台灣時間，時分）；選填，只在有約定日期時才有值");
            entity.Property(value => value.Status).HasMaxLength(20).IsRequired().HasDefaultValue(FollowUpStatuses.Done).HasComment("處理狀態（pending 待處理 / done 已完成）；沒有約定日期時固定為 done");
            entity.Property(value => value.CompletedAt).HasComment("標示完成的時間戳記（UTC）；NULL 表示待處理、單純記錄或舊資料轉入");
            entity.Property(value => value.CompletedBy).HasComment("標示完成的使用者識別碼");
            entity.Property(value => value.CreatedBy).HasComment("撰寫者使用者識別碼");
            entity.Property(value => value.CreatedAt).HasComment("建立時間戳記（UTC）；「最新一筆」的排序依據");
            entity.Property(value => value.UpdatedBy).HasComment("最後修改者使用者識別碼；未修改過為 NULL");
            entity.Property(value => value.UpdatedAt).HasComment("最後更新時間戳記（UTC）");
            entity.Property(value => value.IsDeleted).HasComment("是否已軟刪除");
            entity.Property(value => value.DeletedAt).HasComment("軟刪除時間戳記（UTC）");
            entity.HasIndex(value => new { value.CompanyId, value.ProjectId, value.IsDeleted, value.CreatedAt });
            entity.HasIndex(value => new { value.CompanyId, value.CreatedAt });
            entity.HasIndex(value => new { value.CompanyId, value.Status, value.NextFollowUpOn });
            entity.HasOne<Company>().WithMany().HasForeignKey(value => value.CompanyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Project>().WithMany().HasForeignKey(value => value.ProjectId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ClientContact>().WithMany().HasForeignKey(value => value.ContactId).OnDelete(DeleteBehavior.SetNull);
        });
    }

    /// <summary>站內通知：跟進到期提醒。</summary>
    private static void ConfigureNotifications(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Notification>(entity =>
        {
            entity.ToTable("notifications", table =>
            {
                table.HasComment("站內通知（跟進到期與客戶線上簽回提醒）；同一收件人、類型、專案、日期與來源紀錄只有一則");
                table.HasCheckConstraint("CK_notifications_Type", "Type IN ('followup_due', 'quote_client_accepted', 'quote_client_rejected')");
            });
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Id).HasComment("通知唯一識別碼");
            entity.Property(value => value.CompanyId).HasComment("所屬公司識別碼");
            entity.Property(value => value.UserId).HasComment("收件人使用者識別碼");
            entity.Property(value => value.Type).HasMaxLength(30).IsRequired().HasComment("通知類型（followup_due 跟進到期 / quote_client_accepted 客戶簽回 / quote_client_rejected 客戶婉拒）");
            entity.Property(value => value.ProjectId).HasComment("相關專案識別碼");
            entity.Property(value => value.DueOn).HasComment("觸發通知的日期（台灣日期）；跟進到期為待辦的約定日期");
            entity.Property(value => value.SourceId).HasDefaultValue(Guid.Empty).HasComment("來源紀錄識別碼；跟進到期通知為跟進紀錄，其他通知為空識別碼");
            entity.Property(value => value.CreatedAt).HasComment("通知產生時間戳記（UTC）");
            entity.Property(value => value.ReadAt).HasComment("收件人標示已讀的時間戳記（UTC）；NULL 為未讀");
            entity.HasIndex(value => new { value.UserId, value.Type, value.ProjectId, value.DueOn, value.SourceId }).IsUnique();
            entity.HasIndex(value => new { value.CompanyId, value.UserId, value.ReadAt, value.CreatedAt });
            entity.HasOne<Company>().WithMany().HasForeignKey(value => value.CompanyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(value => value.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Project>().WithMany().HasForeignKey(value => value.ProjectId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    /// <summary>年度／季度業績目標。</summary>
    private static void ConfigureSalesTargets(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SalesTarget>(entity =>
        {
            entity.ToTable("sales_targets", table =>
            {
                table.HasComment("公司、部門與業務之年度／季度業績目標檔");
                table.HasCheckConstraint("CK_sales_targets_Metric", "Metric IN ('shipped', 'accepted', 'orders', 'invoiced')");
                table.HasCheckConstraint("CK_sales_targets_ScopeType", "ScopeType IN ('company', 'department', 'user')");
            });
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Id).HasComment("業績目標唯一識別碼");
            entity.Property(value => value.CompanyId).HasComment("所屬公司識別碼");
            entity.Property(value => value.FiscalYear).HasComment("會計年度（起始月所在西元年）");
            entity.Property(value => value.Metric).HasMaxLength(20).IsRequired().HasDefaultValue("accepted").HasComment("衡量口徑（shipped 出貨 / accepted 報價接受 / orders 接單 / invoiced 開票）");
            entity.Property(value => value.ScopeType).HasMaxLength(20).IsRequired().HasComment("目標層級（company 全公司 / department 部門 / user 個人）");
            entity.Property(value => value.TargetId).HasComment("目標對象識別碼；全公司層級固定為 00000000-0000-0000-0000-000000000000");
            entity.Property(value => value.Q1).HasPrecision(18, 2).HasComment("第 1 季目標金額（未稅）");
            entity.Property(value => value.Q2).HasPrecision(18, 2).HasComment("第 2 季目標金額（未稅）");
            entity.Property(value => value.Q3).HasPrecision(18, 2).HasComment("第 3 季目標金額（未稅）");
            entity.Property(value => value.Q4).HasPrecision(18, 2).HasComment("第 4 季目標金額（未稅）");
            entity.Property(value => value.UpdatedBy).HasComment("最後修改者使用者識別碼");
            entity.Property(value => value.UpdatedAt).HasComment("最後更新時間戳記（UTC）");
            entity.HasIndex(value => new { value.CompanyId, value.FiscalYear, value.Metric, value.ScopeType, value.TargetId }).IsUnique();
            entity.HasIndex(value => new { value.CompanyId, value.FiscalYear, value.Metric });
            entity.HasOne<Company>().WithMany().HasForeignKey(value => value.CompanyId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>專案實際成本／費用支出紀錄。</summary>
    private static void ConfigureExpenses(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ProjectExpense>(entity =>
        {
            entity.ToTable("project_expenses", table =>
            {
                table.HasComment("專案實際成本與費用支出紀錄檔（供預估毛利與實際毛利對比）");
                table.HasCheckConstraint("CK_project_expenses_Category", "Category IN ('material', 'subcontract', 'travel', 'other')");
            });
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Id).HasComment("支出紀錄唯一識別碼");
            entity.Property(value => value.CompanyId).HasComment("所屬公司識別碼");
            entity.Property(value => value.ProjectId).HasComment("所屬專案識別碼");
            entity.Property(value => value.Category).HasMaxLength(20).IsRequired().HasDefaultValue("material").HasComment("支出類別（material 材料採購 / subcontract 外包施工 / travel 差旅交通 / other 其他成本）");
            entity.Property(value => value.ExpenseDate).HasComment("支出發生日期（台灣業務日期）");
            entity.Property(value => value.VendorName).HasMaxLength(200).HasComment("廠商或收款對象名稱");
            entity.Property(value => value.Description).HasMaxLength(300).IsRequired().HasComment("支出項目摘要說明");
            entity.Property(value => value.Amount).HasPrecision(18, 2).HasComment("未稅支出金額");
            entity.Property(value => value.TaxAmount).HasPrecision(18, 2).HasComment("進項稅額");
            entity.Property(value => value.TotalAmount).HasPrecision(18, 2).HasComment("含稅支出合計（由後端計算）");
            entity.Property(value => value.InvoiceNo).HasMaxLength(50).HasComment("進項發票或憑證編號");
            entity.Property(value => value.Note).HasColumnType("text").HasComment("備註說明");
            entity.Property(value => value.IsDeleted).HasComment("是否已軟刪除");
            entity.Property(value => value.DeletedAt).HasComment("軟刪除時間戳記（UTC）");
            entity.Property(value => value.CreatedBy).HasComment("建立者使用者識別碼");
            entity.Property(value => value.CreatedAt).HasComment("建立時間戳記（UTC）");
            entity.Property(value => value.UpdatedBy).HasComment("最後修改者使用者識別碼");
            entity.Property(value => value.UpdatedAt).HasComment("最後更新時間戳記（UTC）");
            entity.HasIndex(value => new { value.CompanyId, value.ProjectId, value.IsDeleted, value.ExpenseDate });
            entity.HasIndex(value => new { value.CompanyId, value.ExpenseDate });
            entity.HasOne<Company>().WithMany().HasForeignKey(value => value.CompanyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Project>().WithMany().HasForeignKey(value => value.ProjectId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    /// <summary>報價單客戶免登入檢視與線上簽回連結。</summary>
    private static void ConfigureQuoteShareLinks(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<QuoteShareLink>(entity =>
        {
            entity.ToTable("quote_share_links", table =>
            {
                table.HasComment("報價單客戶免登入檢視與線上簽回連結紀錄檔（僅存權杖雜湊與簽核存證）");
                table.HasCheckConstraint("CK_quote_share_links_RespondedAction", "RespondedAction IS NULL OR RespondedAction IN ('accepted', 'rejected')");
            });
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Id).HasComment("分享連結唯一識別碼");
            entity.Property(value => value.CompanyId).HasComment("所屬公司識別碼");
            entity.Property(value => value.QuoteId).HasComment("對應報價單識別碼");
            entity.Property(value => value.TokenHash).HasMaxLength(64).IsFixedLength().IsRequired().HasComment("分享權杖 SHA-256 雜湊值");
            entity.Property(value => value.TokenPrefix).HasMaxLength(12).IsRequired().HasComment("分享權杖前 8 碼識別前綴");
            entity.Property(value => value.PinHash).HasMaxLength(160).HasComment("選填存取驗證碼之加鹽雜湊");
            entity.Property(value => value.AllowRespond).HasDefaultValue(true).HasComment("是否允許客戶線上簽回或婉拒");
            entity.Property(value => value.ExpiresAt).HasComment("連結到期時間戳記（UTC）");
            entity.Property(value => value.RevokedAt).HasComment("手動撤銷時間戳記（UTC）");
            entity.Property(value => value.ViewCount).HasComment("客戶開啟檢視累計次數");
            entity.Property(value => value.FirstViewedAt).HasComment("首次開啟檢視時間戳記（UTC）");
            entity.Property(value => value.LastViewedAt).HasComment("最後開啟檢視時間戳記（UTC）");
            entity.Property(value => value.LastViewedIp).HasMaxLength(64).HasComment("最後開啟檢視之來源 IP 位址");
            entity.Property(value => value.RespondedAction).HasMaxLength(20).HasComment("客戶回覆結果（accepted 簽回接受 / rejected 婉拒）");
            entity.Property(value => value.RespondedAt).HasComment("客戶回覆時間戳記（UTC）");
            entity.Property(value => value.ResponderName).HasMaxLength(100).HasComment("客戶簽核人姓名");
            entity.Property(value => value.ResponderTitle).HasMaxLength(100).HasComment("客戶簽核人職稱或部門");
            entity.Property(value => value.ResponderNote).HasColumnType("text").HasComment("客戶簽回備註或婉拒意見");
            entity.Property(value => value.ResponderIp).HasMaxLength(64).HasComment("客戶簽核來源 IP 位址");
            entity.Property(value => value.SignatureDataUrl).HasColumnType("mediumtext").HasComment("客戶手寫簽名 PNG Data URL");
            entity.Property(value => value.CreatedBy).HasComment("建立連結之內部使用者識別碼");
            entity.Property(value => value.CreatedAt).HasComment("建立時間戳記（UTC）");
            entity.HasIndex(value => value.TokenHash).IsUnique();
            entity.HasIndex(value => new { value.CompanyId, value.QuoteId, value.CreatedAt });
            entity.HasOne<Company>().WithMany().HasForeignKey(value => value.CompanyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Quote>().WithMany().HasForeignKey(value => value.QuoteId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    /// <summary>第三階段：報價、品項與匯入。</summary>
    private static void ConfigureQuotes(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Quote>(entity =>
        {
            entity.ToTable("quotes");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.QuoteNo).HasMaxLength(50).IsRequired();
            entity.Property(value => value.Status).HasMaxLength(20).IsRequired();
            entity.Property(value => value.Title).HasMaxLength(200);
            entity.Property(value => value.ClientName).HasMaxLength(200).IsRequired();
            entity.Property(value => value.ClientTaxId).HasMaxLength(20);
            entity.Property(value => value.ClientAddress).HasMaxLength(500);
            entity.Property(value => value.ContactName).HasMaxLength(100);
            entity.Property(value => value.ContactPhone).HasMaxLength(50);
            entity.Property(value => value.ContactEmail).HasMaxLength(200);
            entity.Property(value => value.Currency).HasMaxLength(3).IsFixedLength();
            entity.Property(value => value.ExchangeRate).HasPrecision(18, 6);
            entity.Property(value => value.Subtotal).HasPrecision(18, 2);
            entity.Property(value => value.DiscountType).HasMaxLength(10).IsRequired();
            entity.Property(value => value.DiscountValue).HasPrecision(18, 4);
            entity.Property(value => value.DiscountAmount).HasPrecision(18, 2);
            entity.Property(value => value.TaxType).HasMaxLength(10).IsRequired();
            entity.Property(value => value.TaxRate).HasPrecision(5, 2);
            entity.Property(value => value.NetAmount).HasPrecision(18, 2);
            entity.Property(value => value.TaxAmount).HasPrecision(18, 2);
            entity.Property(value => value.Total).HasPrecision(18, 2);
            entity.Property(value => value.CostTotal).HasPrecision(18, 2);
            entity.Property(value => value.GrossMargin).HasPrecision(18, 2);
            entity.Property(value => value.PaymentTerms).HasMaxLength(500);
            entity.Property(value => value.DeliveryTerms).HasMaxLength(500);
            entity.Property(value => value.Terms).HasColumnType("text");
            entity.Property(value => value.Note).HasColumnType("text");
            entity.Property(value => value.Source).HasMaxLength(20).IsRequired();
            entity.Property(value => value.StatusReason).HasMaxLength(500);
            entity.HasIndex(value => new { value.CompanyId, value.QuoteNo, value.RevisionNo }).IsUnique();
            entity.HasIndex(value => new { value.CompanyId, value.ProjectId });
            entity.HasIndex(value => new { value.CompanyId, value.Status, value.QuoteDate });
            entity.HasIndex(value => new { value.CompanyId, value.AcceptedAt });
            entity.HasIndex(value => new { value.CompanyId, value.ClientId });
            entity.HasOne<Company>().WithMany().HasForeignKey(value => value.CompanyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Project>().WithMany().HasForeignKey(value => value.ProjectId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Client>().WithMany().HasForeignKey(value => value.ClientId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Quote>().WithMany().HasForeignKey(value => value.RevisionOfId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ImportJob>().WithMany().HasForeignKey(value => value.ImportJobId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<QuoteItem>(entity =>
        {
            entity.ToTable("quote_items");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.LineType).HasMaxLength(10).IsRequired();
            entity.Property(value => value.ItemCode).HasMaxLength(50);
            entity.Property(value => value.Name).HasMaxLength(500).IsRequired();
            entity.Property(value => value.Spec).HasColumnType("text");
            entity.Property(value => value.Unit).HasMaxLength(20);
            entity.Property(value => value.Quantity).HasPrecision(18, 4);
            entity.Property(value => value.UnitPrice).HasPrecision(18, 4);
            entity.Property(value => value.DiscountRate).HasPrecision(5, 2);
            entity.Property(value => value.Amount).HasPrecision(18, 2);
            entity.Property(value => value.UnitCost).HasPrecision(18, 4);
            entity.Property(value => value.Remark).HasMaxLength(500);
            entity.Property(value => value.PriceLocked).HasDefaultValue(false).HasComment("議價調整總價時鎖定此列單價，不參與分攤");
            entity.HasIndex(value => new { value.CompanyId, value.QuoteId, value.SortOrder });
            entity.HasOne<Quote>().WithMany(value => value.Items).HasForeignKey(value => value.QuoteId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Product>().WithMany().HasForeignKey(value => value.ProductId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<QuotePaymentTerm>(entity =>
        {
            entity.ToTable("quote_payment_terms", table => table.HasComment("報價單付款條件分期；各期金額加總須等於報價總價"));
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Id).HasComment("分期識別碼");
            entity.Property(value => value.CompanyId).HasComment("所屬公司識別碼");
            entity.Property(value => value.QuoteId).HasComment("所屬報價單識別碼");
            entity.Property(value => value.SortOrder).HasComment("排列順序");
            entity.Property(value => value.Description).HasMaxLength(200).IsRequired().HasComment("款項說明（如訂金、第一批到貨、驗收後）");
            entity.Property(value => value.InputMode).HasMaxLength(10).IsRequired().HasComment("輸入方式：percent 比例、amount 金額");
            entity.Property(value => value.Percent).HasPrecision(7, 4).HasComment("比例（百分比）；僅比例輸入時有值");
            entity.Property(value => value.Amount).HasPrecision(18, 2).HasComment("該期金額，由後端依報價總價換算");
            entity.Property(value => value.DeliveryTerms).HasMaxLength(500).HasComment("該期對應的交貨條件（多行文字，選填）；與付款 1:1");
            entity.HasIndex(value => new { value.CompanyId, value.QuoteId, value.SortOrder });
            entity.HasOne<Quote>().WithMany(value => value.PaymentSchedule).HasForeignKey(value => value.QuoteId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Product>(entity =>
        {
            entity.ToTable("products");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Code).HasMaxLength(50).IsRequired();
            entity.Property(value => value.Name).HasMaxLength(200).IsRequired();
            entity.Property(value => value.Spec).HasMaxLength(500);
            entity.Property(value => value.Unit).HasMaxLength(20);
            entity.Property(value => value.Category).HasMaxLength(100);
            entity.Property(value => value.DefaultPrice).HasPrecision(18, 4);
            entity.Property(value => value.DefaultCost).HasPrecision(18, 4);
            entity.HasIndex(value => new { value.CompanyId, value.Code }).IsUnique();
            entity.HasIndex(value => new { value.CompanyId, value.Name });
            entity.HasOne<Company>().WithMany().HasForeignKey(value => value.CompanyId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ImportJob>(entity =>
        {
            entity.ToTable("import_jobs");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Kind).HasMaxLength(20).IsRequired();
            entity.Property(value => value.FileName).HasMaxLength(255).IsRequired();
            entity.Property(value => value.Status).HasMaxLength(20).IsRequired();
            entity.Property(value => value.PreviewJson).HasColumnType("longtext");
            entity.Property(value => value.ErrorsJson).HasColumnType("longtext");
            entity.HasIndex(value => new { value.CompanyId, value.Status, value.CreatedAt });
            entity.HasOne<Company>().WithMany().HasForeignKey(value => value.CompanyId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<ImportMappingProfile>().WithMany().HasForeignKey(value => value.MappingProfileId).OnDelete(DeleteBehavior.SetNull);
            entity.HasOne<Project>().WithMany().HasForeignKey(value => value.TargetProjectId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ImportMappingProfile>(entity =>
        {
            entity.ToTable("import_mapping_profiles");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Name).HasMaxLength(100).IsRequired();
            entity.Property(value => value.SheetName).HasMaxLength(100);
            entity.Property(value => value.ColumnMapJson).HasColumnType("longtext");
            entity.Property(value => value.CellMapJson).HasColumnType("longtext");
            entity.HasIndex(value => new { value.CompanyId, value.Name }).IsUnique();
            entity.HasOne<Company>().WithMany().HasForeignKey(value => value.CompanyId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>第二階段：客戶、專案與單號。</summary>
    private static void ConfigureBusiness(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Client>(entity =>
        {
            entity.ToTable("clients");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Code).HasMaxLength(50).IsRequired();
            entity.Property(value => value.Name).HasMaxLength(200).IsRequired();
            entity.Property(value => value.ShortName).HasMaxLength(100);
            entity.Property(value => value.TaxId).HasMaxLength(20);
            entity.Property(value => value.Industry).HasMaxLength(100);
            entity.Property(value => value.Phone).HasMaxLength(50);
            entity.Property(value => value.Fax).HasMaxLength(50);
            entity.Property(value => value.Email).HasMaxLength(200);
            entity.Property(value => value.Address).HasMaxLength(500);
            entity.Property(value => value.InvoiceTitle).HasMaxLength(200);
            entity.Property(value => value.InvoiceAddress).HasMaxLength(500);
            entity.Property(value => value.PaymentTerms).HasMaxLength(200);
            entity.Property(value => value.Status).HasMaxLength(20).IsRequired();
            entity.Property(value => value.Note).HasColumnType("text");
            entity.HasIndex(value => new { value.CompanyId, value.Code }).IsUnique();
            entity.HasIndex(value => new { value.CompanyId, value.TaxId });
            entity.HasIndex(value => new { value.CompanyId, value.Name });
            entity.HasIndex(value => new { value.CompanyId, value.OwnerUserId });
            entity.HasIndex(value => new { value.CompanyId, value.DepartmentId });
            entity.HasOne<Department>().WithMany().HasForeignKey(value => value.DepartmentId).OnDelete(DeleteBehavior.SetNull);
            entity.HasOne<Company>().WithMany().HasForeignKey(value => value.CompanyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Client>().WithMany().HasForeignKey(value => value.ParentClientId).OnDelete(DeleteBehavior.SetNull);
            entity.HasOne<User>().WithMany().HasForeignKey(value => value.OwnerUserId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ClientContact>(entity =>
        {
            entity.ToTable("client_contacts");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Name).HasMaxLength(100).IsRequired();
            entity.Property(value => value.Title).HasMaxLength(100);
            entity.Property(value => value.Phone).HasMaxLength(50);
            entity.Property(value => value.Mobile).HasMaxLength(50);
            entity.Property(value => value.Email).HasMaxLength(200);
            entity.Property(value => value.Note).HasMaxLength(500);
            entity.HasIndex(value => new { value.CompanyId, value.ClientId });
            entity.HasOne<Client>().WithMany().HasForeignKey(value => value.ClientId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Project>(entity =>
        {
            entity.ToTable("projects");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.ProjectNo).HasMaxLength(50).IsRequired();
            entity.Property(value => value.Name).HasMaxLength(200).IsRequired();
            entity.Property(value => value.Status).HasMaxLength(20).IsRequired()
                .HasComment("專案狀態：evaluating 評估中、lost 未成案、in_progress 執行中、completed 已完成、under_warranty 保固中、warranty_expired 已過保、closed 已結案");
            entity.Property(value => value.WonAt).HasComment("成交時間（第一次進入執行中，通常是客戶接受報價）；戰情室成交率以此計算");
            entity.Property(value => value.ExpectedAmount).HasPrecision(18, 2);
            entity.Property(value => value.ContractAmount).HasPrecision(18, 2);
            entity.Property(value => value.ContractTotal).HasPrecision(18, 2);
            entity.Property(value => value.Currency).HasMaxLength(3).IsFixedLength();
            entity.Property(value => value.Description).HasColumnType("text");
            entity.HasIndex(value => new { value.CompanyId, value.ProjectNo }).IsUnique();
            entity.HasIndex(value => new { value.CompanyId, value.Status, value.CreatedAt });
            entity.HasIndex(value => new { value.CompanyId, value.StartDate });
            entity.HasIndex(value => new { value.CompanyId, value.EndDate });
            entity.HasIndex(value => new { value.CompanyId, value.ExpectedAmount });
            entity.HasIndex(value => new { value.CompanyId, value.ContractAmount });
            entity.HasIndex(value => new { value.CompanyId, value.ClientId });
            entity.HasIndex(value => new { value.CompanyId, value.DepartmentId });
            entity.HasIndex(value => new { value.CompanyId, value.OwnerUserId });
            entity.Property(value => value.LastFollowUpAt).HasComment("最新一筆跟進紀錄的建立時間（UTC）；由跟進紀錄重算");
            entity.Property(value => value.NextFollowUpOn).HasComment("下次聯絡日（台灣日期）；所有待處理跟進紀錄中最早的約定日期，沒有待處理時為 NULL");
            entity.HasIndex(value => new { value.CompanyId, value.NextFollowUpOn });
            entity.HasOne<Company>().WithMany().HasForeignKey(value => value.CompanyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(value => value.Client).WithMany().HasForeignKey(value => value.ClientId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Department>().WithMany().HasForeignKey(value => value.DepartmentId).OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(value => value.Owner).WithMany().HasForeignKey(value => value.OwnerUserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProjectMember>(entity =>
        {
            entity.ToTable("project_members");
            entity.HasKey(value => new { value.ProjectId, value.UserId });
            entity.Property(value => value.ProjectRole).HasMaxLength(20).IsRequired();
            entity.HasIndex(value => new { value.CompanyId, value.UserId });
            entity.HasOne<Project>().WithMany(value => value.Members).HasForeignKey(value => value.ProjectId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(value => value.User).WithMany().HasForeignKey(value => value.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProjectStatusHistory>(entity =>
        {
            entity.ToTable("project_status_histories");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.FromStatus).HasMaxLength(20);
            entity.Property(value => value.ToStatus).HasMaxLength(20).IsRequired();
            entity.Property(value => value.Reason).HasMaxLength(500);
            entity.HasIndex(value => new { value.CompanyId, value.ProjectId, value.ChangedAt });
            entity.HasOne<Project>().WithMany().HasForeignKey(value => value.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<NumberSequence>(entity =>
        {
            entity.ToTable("number_sequences");
            entity.HasKey(value => new { value.CompanyId, value.DocType, value.Period });
            entity.Property(value => value.DocType).HasMaxLength(20);
            entity.Property(value => value.Period).HasMaxLength(10);
            entity.Property(value => value.Prefix).HasMaxLength(20).IsRequired();
            entity.HasOne<Company>().WithMany().HasForeignKey(value => value.CompanyId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnforceCompanyOwnership();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnforceCompanyOwnership();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// 新增時填入目前公司並拒絕其他公司的值；修改時禁止變更 CompanyId。
    /// </summary>
    /// <remarks>
    /// 沒有公司範圍的流程（登入、platform scope）可以寫入明確指定的 CompanyId，但不得留空；
    /// 這類流程只存在於 Identity 與平台開通，且都會寫 audit。
    /// </remarks>
    private void EnforceCompanyOwnership()
    {
        var currentCompanyId = CurrentCompanyId;
        foreach (EntityEntry<ICompanyOwned> entry in ChangeTracker.Entries<ICompanyOwned>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    if (entry.Entity.CompanyId == Guid.Empty)
                    {
                        entry.Entity.CompanyId = currentCompanyId ?? throw new InvalidOperationException($"{entry.Metadata.ClrType.Name} 缺少公司範圍。");
                    }
                    else if (currentCompanyId is Guid companyId && entry.Entity.CompanyId != companyId)
                    {
                        throw new InvalidOperationException($"{entry.Metadata.ClrType.Name} 不可寫入其他公司的資料。");
                    }
                    break;
                case EntityState.Modified when entry.Property(nameof(ICompanyOwned.CompanyId)).IsModified:
                    throw new InvalidOperationException($"{entry.Metadata.ClrType.Name} 不可變更所屬公司。");
            }
        }
    }
}
