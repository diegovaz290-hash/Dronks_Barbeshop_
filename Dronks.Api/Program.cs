using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Dronks.Api;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Microsoft.AspNetCore.HttpOverrides;

// Necessário: o modelo usa DateTime (data do agendamento) em coluna timestamptz; sem isto o Npgsql 6+ recusa datas sem Kind=Utc.
AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

// Content root = pasta do projeto (appsettings.json e wwwroot sempre os de Dronks.Api, mesmo se iniciado de outra pasta).
var projectDir = Helpers.FindProjectDir();
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = projectDir, WebRootPath = Path.Combine(projectDir, "wwwroot") });

// Porta: usa a de appsettings (Urls); se estiver ocupada, escolhe a próxima livre.
var chosenUrl = Helpers.PickFreeUrl(builder.Configuration["Urls"] ?? "http://localhost:5080");
builder.WebHost.UseUrls(chosenUrl);

// ---------- Banco de dados (PostgreSQL) ----------
var connectionString = Helpers.ResolveConnectionString(builder.Configuration);
builder.Services.AddDbContext<AppDb>(o => o.UseNpgsql(connectionString));

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(builder.Configuration["Frontend:AllowedOrigin"] ?? "http://localhost:5080", "https://localhost:5001")
    .AllowAnyHeader().AllowAnyMethod()));

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("public", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
    options.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(5), QueueLimit = 0, AutoReplenishment = true }));
});

var jwtKey = builder.Configuration["Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey) || jwtKey.Length < 32)
    throw new InvalidOperationException("Jwt:Key precisa ter pelo menos 32 caracteres. Edite o appsettings.json.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o => o.TokenValidationParameters = new TokenValidationParameters
{
    ValidateIssuer = true, ValidateAudience = true, ValidateIssuerSigningKey = true, ValidateLifetime = true,
    ValidIssuer = builder.Configuration["Jwt:Issuer"], ValidAudience = builder.Configuration["Jwt:Audience"],
    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
});
builder.Services.AddAuthorization();

// Atrás de túnel/proxy (Cloudflare, ngrok, Nginx...) usa o IP real do visitante nos limites de acesso. Só confia em proxies locais.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // Em hospedagem (Railway, Render, Caddy...) o proxy NÃO é local: BehindProxy=true confia no proxy da plataforma.
    if (builder.Configuration.GetValue<bool>("BehindProxy")) { o.KnownNetworks.Clear(); o.KnownProxies.Clear(); }
});

var app = builder.Build();
app.UseDefaultFiles(); app.UseStaticFiles();
app.UseForwardedHeaders();
app.UseCors(); app.UseRateLimiter(); app.UseAuthentication(); app.UseAuthorization();

// ---------- Inicialização do banco: cria o banco/tabelas e aplica ajustes (idempotente) ----------
app.Logger.LogInformation("Conectando ao PostgreSQL: {Conn}", Helpers.Safe(connectionString));
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDb>();
    for (var attempt = 1; ; attempt++)
    {
        try { await db.Database.EnsureCreatedAsync(); break; }
        catch (Exception ex) when (attempt < 8 && !(ex.GetBaseException() is PostgresException { SqlState: "28P01" }))
        {
            app.Logger.LogWarning("Banco indisponível (tentativa {N}/8): {Msg}", attempt, ex.GetBaseException().Message);
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex)
        {
            if (ex.GetBaseException() is PostgresException { SqlState: "28P01" })
                app.Logger.LogCritical("SENHA DO POSTGRESQL INCORRETA. Rode CONFIGURAR-BANCO.bat para informar a senha do usuário postgres do seu computador.");
            app.Logger.LogCritical("Não foi possível conectar ao PostgreSQL ({Conn}). Verifique se o serviço está ligado e se host/usuário/senha em ConnectionStrings:Postgres estão corretos. Detalhe: {Msg}", Helpers.Safe(connectionString), ex.GetBaseException().Message);
            throw;
        }
    }
    await db.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS \"Barbers\" (\"Id\" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, \"Name\" varchar(100) NOT NULL, \"Bio\" text NOT NULL DEFAULT '', \"PhotoUrl\" text NOT NULL DEFAULT '', \"Active\" boolean NOT NULL DEFAULT TRUE)");
    await db.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS \"ShopSettings\" (\"Id\" integer PRIMARY KEY, \"Name\" varchar(100) NOT NULL DEFAULT 'Dronks Barbeshop', \"Tagline\" varchar(200) NOT NULL DEFAULT '', \"LogoUrl\" text NOT NULL DEFAULT '')");
    await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"Bookings\" ADD COLUMN IF NOT EXISTS \"BarberId\" integer NULL");
    await db.Database.ExecuteSqlRawAsync("DROP INDEX IF EXISTS \"IX_Bookings_Date_Time\"");
    await db.Database.ExecuteSqlRawAsync("DROP INDEX IF EXISTS \"IX_Bookings_Date_Time_ActiveUnique\"");
    await db.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX IF NOT EXISTS \"IX_Bookings_Date_Time_Barber_ActiveUnique\" ON \"Bookings\" (\"Date\", \"Time\", \"BarberId\") WHERE \"Status\" <> 'Cancelado' AND \"BarberId\" IS NOT NULL");

    var email = builder.Configuration["Admin:Email"];
    var adminPw = builder.Configuration["Admin:InitialPassword"];
    if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(adminPw))
        throw new InvalidOperationException("Configure Admin:Email e Admin:InitialPassword no appsettings.json.");
    email = email.Trim();
    // A senha do administrador é sempre a do appsettings.json: se você mudar o arquivo e reiniciar, a senha do banco é atualizada.
    var adminRow = await db.Admins.FirstOrDefaultAsync(x => x.Email.ToLower() == email.ToLower());
    if (adminRow is null) { db.Admins.Add(new AdminUser { Email = email, PasswordHash = BCrypt.Net.BCrypt.HashPassword(adminPw) }); app.Logger.LogInformation("Administrador criado: {Email}", email); }
    else if (!BCrypt.Net.BCrypt.Verify(adminPw, adminRow.PasswordHash)) { adminRow.PasswordHash = BCrypt.Net.BCrypt.HashPassword(adminPw); app.Logger.LogInformation("Senha do administrador {Email} sincronizada com o appsettings.json.", email); }
    if (!await db.ShopSettings.AnyAsync()) db.ShopSettings.Add(new ShopSettings { Id = 1 });
    if (!await db.Services.AnyAsync())
        db.Services.AddRange(
            new BarberService { Name = "Corte", Description = "Corte tradicional", Price = 35, DurationMinutes = 30 },
            new BarberService { Name = "Barba", Description = "Barba e acabamento", Price = 25, DurationMinutes = 25 },
            new BarberService { Name = "Corte + Barba", Description = "Combo", Price = 55, DurationMinutes = 50 });
    await db.SaveChangesAsync();
    app.Logger.LogInformation("Banco de dados conectado e pronto.");
}
app.Logger.LogInformation("Arquivos do site em: {Dir} (index.html encontrado: {Ok})", app.Environment.WebRootPath, File.Exists(Path.Combine(app.Environment.WebRootPath ?? "", "index.html")));
var baseUrl = chosenUrl.Replace("0.0.0.0", "localhost").TrimEnd('/');
app.Logger.LogInformation("=== ACESSE O PAINEL EM: {Admin}  |  SITE: {Site} ===", baseUrl + "/admin.html", baseUrl + "/");

// ---------- API pública ----------
app.MapGet("/api/health", async (AppDb db) =>
{
    var ok = false;
    try { ok = await db.Database.CanConnectAsync(); } catch { }
    return ok ? Results.Ok(new { status = "ok", database = "conectado", app = "Dronks Barbeshop API" })
              : Results.Json(new { status = "erro", database = "sem conexão", app = "Dronks Barbeshop API" }, statusCode: 503);
}).RequireRateLimiting("public");

app.MapGet("/api/config", (IConfiguration cfg) => Results.Ok(new { whatsappNumber = cfg["WhatsApp:Number"] ?? "", paymentsOnlineEnabled = false, message = "Pagamento online ainda não integrado; a seleção é somente preferência de pagamento no local." }));

app.MapGet("/api/shop", async (AppDb db) =>
{
    var s = await db.ShopSettings.FirstOrDefaultAsync() ?? new ShopSettings();
    return Results.Ok(new { s.Name, s.Tagline, s.LogoUrl });
}).RequireRateLimiting("public");

app.MapGet("/api/services", async (AppDb db) => await db.Services.Where(s => s.Active).OrderBy(s => s.Name).ToListAsync());

app.MapGet("/api/barbers", async (AppDb db) => await db.Barbers.Where(x => x.Active).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name, x.Bio, x.PhotoUrl }).ToListAsync()).RequireRateLimiting("public");

app.MapGet("/api/availability", async (DateTime date, int barberId, int serviceId, AppDb db) =>
{
    if (date.Date < DateTime.Today) return Results.BadRequest(new { message = "Escolha uma data de hoje ou futura." });
    if (!await db.Barbers.AnyAsync(x => x.Id == barberId && x.Active)) return Results.BadRequest(new { message = "Selecione um barbeiro ativo." });
    var requestedService = await db.Services.FirstOrDefaultAsync(x => x.Id == serviceId && x.Active);
    if (requestedService is null) return Results.BadRequest(new { message = "Selecione um serviço ativo." });
    var requestedDuration = requestedService.DurationMinutes;
    var occupied = await db.Bookings.Where(b => b.Date.Date == date.Date && b.BarberId == barberId && b.Status != "Cancelado")
        .Select(b => new { b.Time, Duration = b.Service != null ? b.Service.DurationMinutes : 30 }).ToListAsync();
    var slots = new TimeOnly[] { new(9, 0), new(9, 30), new(10, 0), new(10, 30), new(11, 0), new(11, 30), new(13, 0), new(13, 30), new(14, 0), new(14, 30), new(15, 0), new(15, 30), new(16, 0), new(16, 30), new(17, 0), new(17, 30), new(18, 0) };
    var available = slots.Where(slot => slot.AddMinutes(requestedDuration) <= new TimeOnly(19, 0)
        && !occupied.Any(b => slot.ToTimeSpan() < b.Time.ToTimeSpan().Add(TimeSpan.FromMinutes(b.Duration)) && b.Time.ToTimeSpan() < slot.ToTimeSpan().Add(TimeSpan.FromMinutes(requestedDuration))));
    return Results.Ok(new { date = date.Date.ToString("yyyy-MM-dd"), barberId, availableTimes = available.Select(t => t.ToString("HH:mm")).ToArray() });
}).RequireRateLimiting("public");

app.MapPost("/api/bookings", async (BookingRequest req, AppDb db) =>
{
    if (string.IsNullOrWhiteSpace(req.ClientName) || req.ClientName.Trim().Length > 100 || string.IsNullOrWhiteSpace(req.Phone) || req.Phone.Trim().Length > 25 || req.ServiceId <= 0 || !req.BarberId.HasValue || req.Date.Date < DateTime.Today || req.Time < new TimeOnly(9, 0) || req.Time > new TimeOnly(18, 0))
        return Results.BadRequest(new { message = "Preencha nome, telefone, serviço e uma data válida." });
    var service = await db.Services.FirstOrDefaultAsync(s => s.Id == req.ServiceId && s.Active);
    if (service is null) return Results.BadRequest(new { message = "Serviço não encontrado." });
    if (!await db.Barbers.AnyAsync(x => x.Id == req.BarberId!.Value && x.Active)) return Results.BadRequest(new { message = "Barbeiro indisponível. Escolha outro profissional." });
    var dayBookings = await db.Bookings.Where(b => b.Date.Date == req.Date.Date && b.BarberId == req.BarberId && b.Status != "Cancelado").Include(b => b.Service).ToListAsync();
    var requestedStart = req.Time.ToTimeSpan(); var requestedEnd = requestedStart.Add(TimeSpan.FromMinutes(service.DurationMinutes));
    if (dayBookings.Any(b => requestedStart < b.Time.ToTimeSpan().Add(TimeSpan.FromMinutes(b.Service?.DurationMinutes ?? 30)) && b.Time.ToTimeSpan() < requestedEnd))
        return Results.Conflict(new { message = "Este barbeiro já tem um atendimento nesse período. Atualize os horários e escolha outro." });
    var booking = new Booking { BarberId = req.BarberId, ClientName = req.ClientName.Trim(), Phone = req.Phone.Trim(), ServiceId = service.Id, Date = req.Date.Date, Time = req.Time, PaymentMethod = req.PaymentMethod ?? "Pix no local", Status = "Pendente" };
    db.Bookings.Add(booking);
    try { await db.SaveChangesAsync(); }
    catch (DbUpdateException) { return Results.Conflict(new { message = "Este horário acabou de ser reservado por outra pessoa. Atualize a disponibilidade e escolha outro horário." }); }
    return Results.Created($"/api/bookings/{booking.Id}", new { booking.Id, booking.Status, service.Name, service.Price });
}).RequireRateLimiting("public");

// ---------- Login do administrador ----------
app.MapPost("/api/admin/login", async (LoginRequest req, AppDb db, IConfiguration cfg) =>
{
    var typed = (req.Email ?? "").Trim().ToLower();
    var admin = await db.Admins.FirstOrDefaultAsync(a => a.Email.ToLower() == typed);
    if (admin is null || string.IsNullOrEmpty(req.Password) || !BCrypt.Net.BCrypt.Verify(req.Password, admin.PasswordHash)) return Results.Unauthorized();
    var claims = new[] { new Claim(ClaimTypes.Name, admin.Email), new Claim(ClaimTypes.Role, "Admin") };
    var token = new JwtSecurityToken(cfg["Jwt:Issuer"], cfg["Jwt:Audience"], claims, expires: DateTime.UtcNow.AddHours(8),
        signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(cfg["Jwt:Key"]!)), SecurityAlgorithms.HmacSha256));
    return Results.Ok(new { token = new JwtSecurityTokenHandler().WriteToken(token), expiresInHours = 8 });
}).RequireRateLimiting("login");

// ---------- API administrativa (tudo exige login) ----------
var adminApi = app.MapGroup("/api/admin").RequireAuthorization(p => p.RequireRole("Admin"));

// Resumo para o painel único
adminApi.MapGet("/summary", async (AppDb db, IConfiguration cfg) =>
{
    var today = DateTime.Today;
    var canConnect = false;
    try { canConnect = await db.Database.CanConnectAsync(); } catch { }
    return Results.Ok(new
    {
        database = canConnect ? "conectado" : "sem conexão",
        bookingsToday = await db.Bookings.CountAsync(b => b.Date.Date == today && b.Status != "Cancelado"),
        pending = await db.Bookings.CountAsync(b => b.Status == "Pendente"),
        activeBarbers = await db.Barbers.CountAsync(b => b.Active),
        activeServices = await db.Services.CountAsync(s => s.Active),
        whatsappConfigured = !string.IsNullOrWhiteSpace(cfg["WhatsApp:Number"])
    });
});

// Agendamentos
adminApi.MapGet("/bookings", async (AppDb db) => await db.Bookings.Include(b => b.Service).Include(b => b.Barber).OrderByDescending(b => b.Date).ThenByDescending(b => b.Time).ToListAsync());
adminApi.MapPatch("/bookings/{id:int}/status", async (int id, StatusRequest req, AppDb db) =>
{
    var b = await db.Bookings.FindAsync(id); if (b is null) return Results.NotFound();
    if (!new[] { "Pendente", "Confirmado", "Concluído", "Cancelado" }.Contains(req.Status)) return Results.BadRequest(new { message = "Status inválido." });
    b.Status = req.Status; await db.SaveChangesAsync(); return Results.Ok(b);
});

// Serviços
adminApi.MapGet("/services", async (AppDb db) => await db.Services.OrderByDescending(s => s.Active).ThenBy(s => s.Name).ToListAsync());
adminApi.MapPost("/services", async (ServiceRequest req, AppDb db) =>
{
    if (string.IsNullOrWhiteSpace(req.Name) || req.Name.Length > 100 || req.Price < 0 || req.DurationMinutes < 5 || req.DurationMinutes > 480) return Results.BadRequest(new { message = "Informe nome, preço (≥ 0) e duração entre 5 e 480 minutos." });
    var s = new BarberService { Name = req.Name.Trim(), Description = req.Description ?? "", Price = req.Price, DurationMinutes = req.DurationMinutes, Active = true };
    db.Services.Add(s); await db.SaveChangesAsync(); return Results.Created($"/api/services/{s.Id}", s);
});
adminApi.MapPut("/services/{id:int}", async (int id, ServiceRequest req, AppDb db) =>
{
    var s = await db.Services.FindAsync(id); if (s is null) return Results.NotFound();
    if (string.IsNullOrWhiteSpace(req.Name) || req.Name.Length > 100 || req.Price < 0 || req.DurationMinutes < 5 || req.DurationMinutes > 480) return Results.BadRequest(new { message = "Informe nome, preço (≥ 0) e duração entre 5 e 480 minutos." });
    s.Name = req.Name.Trim(); s.Description = req.Description ?? ""; s.Price = req.Price; s.DurationMinutes = req.DurationMinutes;
    if (req.Active.HasValue) s.Active = req.Active.Value;
    await db.SaveChangesAsync(); return Results.Ok(s);
});
adminApi.MapDelete("/services/{id:int}", async (int id, AppDb db) => { var s = await db.Services.FindAsync(id); if (s is null) return Results.NotFound(); s.Active = false; await db.SaveChangesAsync(); return Results.NoContent(); });

// Barbeiros
adminApi.MapGet("/barbers", async (AppDb db) => await db.Barbers.OrderByDescending(x => x.Active).ThenBy(x => x.Name).ToListAsync());
adminApi.MapPost("/barbers", async (BarberRequest req, AppDb db) =>
{
    if (string.IsNullOrWhiteSpace(req.Name) || req.Name.Trim().Length > 100) return Results.BadRequest(new { message = "Informe um nome válido." });
    var b = new Barber { Name = req.Name.Trim(), Bio = req.Bio ?? "", Active = req.Active };
    db.Barbers.Add(b); await db.SaveChangesAsync(); return Results.Created($"/api/admin/barbers/{b.Id}", b);
});
adminApi.MapPut("/barbers/{id:int}", async (int id, BarberRequest req, AppDb db) =>
{
    var b = await db.Barbers.FindAsync(id); if (b is null) return Results.NotFound();
    if (string.IsNullOrWhiteSpace(req.Name) || req.Name.Trim().Length > 100) return Results.BadRequest(new { message = "Informe um nome válido." });
    b.Name = req.Name.Trim(); b.Bio = req.Bio ?? ""; b.Active = req.Active; await db.SaveChangesAsync(); return Results.Ok(b);
});
// Foto de perfil do barbeiro (JPG/PNG/WEBP, até 5 MB). DisableAntiforgery é necessário no .NET 8 para IFormFile em minimal API;
// a rota é protegida por JWT no cabeçalho (não por cookie), então não há risco de CSRF.
adminApi.MapPost("/barbers/{id:int}/photo", async (int id, IFormFile photo, AppDb db, IWebHostEnvironment env) =>
{
    var b = await db.Barbers.FindAsync(id); if (b is null) return Results.NotFound();
    var (url, error) = await Helpers.SaveImage(photo, "barbers", $"barber-{id}", env, b.PhotoUrl);
    if (url is null) return Results.BadRequest(new { message = error });
    b.PhotoUrl = url; await db.SaveChangesAsync();
    return Results.Ok(new { photoUrl = b.PhotoUrl });
}).DisableAntiforgery();
adminApi.MapDelete("/barbers/{id:int}", async (int id, AppDb db) => { var b = await db.Barbers.FindAsync(id); if (b is null) return Results.NotFound(); b.Active = false; await db.SaveChangesAsync(); return Results.NoContent(); });

// Dados e logotipo da barbearia
adminApi.MapGet("/shop", async (AppDb db) => await db.ShopSettings.FirstOrDefaultAsync() ?? new ShopSettings());
adminApi.MapPut("/shop", async (ShopRequest req, AppDb db) =>
{
    if (string.IsNullOrWhiteSpace(req.Name) || req.Name.Trim().Length > 100 || (req.Tagline?.Length ?? 0) > 200) return Results.BadRequest(new { message = "Informe o nome (até 100) e um slogan de até 200 caracteres." });
    var s = await db.ShopSettings.FirstOrDefaultAsync();
    if (s is null) { s = new ShopSettings { Id = 1 }; db.ShopSettings.Add(s); }
    s.Name = req.Name.Trim(); s.Tagline = req.Tagline?.Trim() ?? "";
    await db.SaveChangesAsync(); return Results.Ok(s);
});
adminApi.MapPost("/shop/logo", async (IFormFile logo, AppDb db, IWebHostEnvironment env) =>
{
    var s = await db.ShopSettings.FirstOrDefaultAsync();
    if (s is null) { s = new ShopSettings { Id = 1 }; db.ShopSettings.Add(s); }
    var (url, error) = await Helpers.SaveImage(logo, "shop", "logo", env, s.LogoUrl);
    if (url is null) return Results.BadRequest(new { message = error });
    s.LogoUrl = url; await db.SaveChangesAsync();
    return Results.Ok(new { logoUrl = s.LogoUrl });
}).DisableAntiforgery();
adminApi.MapDelete("/shop/logo", async (AppDb db, IWebHostEnvironment env) =>
{
    var s = await db.ShopSettings.FirstOrDefaultAsync(); if (s is null) return Results.NoContent();
    Helpers.DeleteUpload(s.LogoUrl, env); s.LogoUrl = ""; await db.SaveChangesAsync(); return Results.NoContent();
});

app.Run();
