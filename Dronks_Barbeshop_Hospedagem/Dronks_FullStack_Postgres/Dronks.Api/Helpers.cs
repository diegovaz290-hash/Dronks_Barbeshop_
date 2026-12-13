using Npgsql;

namespace Dronks.Api;

public static class Helpers
{
    /// <summary>
    /// Aceita a conexão em 3 formas (ordem de prioridade):
    /// 1) variável de ambiente DATABASE_URL (postgres://usuario:senha@host:5432/banco) — comum em hospedagens;
    /// 2) ConnectionStrings:Postgres do appsettings.json;
    /// 3) variável de ambiente ConnectionStrings__Postgres (o .NET já lê sozinho no item 2).
    /// </summary>
    public static string ResolveConnectionString(IConfiguration cfg)
    {
        var url = Environment.GetEnvironmentVariable("DATABASE_URL");
        if (!string.IsNullOrWhiteSpace(url))
        {
            var u = new Uri(url);
            var ui = u.UserInfo.Split(':', 2);
            var csb = new NpgsqlConnectionStringBuilder
            {
                Host = u.Host,
                Port = u.Port > 0 ? u.Port : 5432,
                Database = u.AbsolutePath.TrimStart('/'),
                Username = Uri.UnescapeDataString(ui[0]),
                Password = ui.Length > 1 ? Uri.UnescapeDataString(ui[1]) : ""
            };
            if (url.Contains("sslmode=require", StringComparison.OrdinalIgnoreCase)) csb.SslMode = SslMode.Require;
            return csb.ConnectionString;
        }
        return cfg.GetConnectionString("Postgres")
            ?? throw new InvalidOperationException("Configure ConnectionStrings:Postgres no appsettings.json (ou a variável DATABASE_URL).");
    }

    /// <summary>Mostra a conexão sem a senha, para logs.</summary>
    public static string Safe(string cs)
    {
        var b = new NpgsqlConnectionStringBuilder(cs);
        return $"Host={b.Host};Port={b.Port};Database={b.Database};Username={b.Username}";
    }

    /// <summary>Acha a pasta do projeto (onde está Dronks.Api.csproj), não importa de onde a API foi iniciada (F5, dotnet run, tarefa do VS Code).</summary>
    public static string FindProjectDir()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var d = new DirectoryInfo(start);
            while (d is not null)
            {
                if (File.Exists(Path.Combine(d.FullName, "Dronks.Api.csproj"))) return d.FullName;
                var sub = Path.Combine(d.FullName, "Dronks.Api");
                if (File.Exists(Path.Combine(sub, "Dronks.Api.csproj"))) return sub;
                d = d.Parent;
            }
        }
        return Directory.GetCurrentDirectory();
    }

    /// <summary>Se a porta pedida estiver ocupada, usa a próxima livre (até +20), em vez de derrubar a API.</summary>
    public static string PickFreeUrl(string urls)
    {
        var first = urls.Split(';')[0].Trim();
        if (!Uri.TryCreate(first, UriKind.Absolute, out var u)) return urls;
        for (var p = u.Port; p < u.Port + 20; p++)
        {
            try
            {
                var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, p);
                l.Start(); l.Stop();
                return first.Replace(":" + u.Port, ":" + p);
            }
            catch (System.Net.Sockets.SocketException) { }
        }
        return first;
    }

    // Detecta o tipo real da imagem pelos primeiros bytes (não confia só na extensão).
    static string? DetectExt(byte[] h)
    {
        if (h.Length >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) return ".jpg";
        if (h.Length >= 8 && h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47 && h[4] == 0x0D && h[5] == 0x0A && h[6] == 0x1A && h[7] == 0x0A) return ".png";
        if (h.Length >= 12 && h[0] == 'R' && h[1] == 'I' && h[2] == 'F' && h[3] == 'F' && h[8] == 'W' && h[9] == 'E' && h[10] == 'B' && h[11] == 'P') return ".webp";
        return null;
    }

    /// <summary>Valida e salva a imagem em wwwroot/uploads/{subfolder}. Remove o arquivo antigo, se houver.</summary>
    public static async Task<(string? Url, string? Error)> SaveImage(IFormFile? file, string subfolder, string prefix, IWebHostEnvironment env, string? oldUrl, long maxBytes = 5 * 1024 * 1024)
    {
        if (file is null || file.Length == 0) return (null, "Selecione uma imagem.");
        if (file.Length > maxBytes) return (null, $"A imagem deve ter até {maxBytes / 1024 / 1024} MB.");

        var header = new byte[12];
        await using (var s = file.OpenReadStream()) { await s.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false); }
        var ext = DetectExt(header);
        if (ext is null) return (null, "Use uma imagem JPG, PNG ou WEBP válida.");

        var root = env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot");
        var folder = Path.Combine(root, "uploads", subfolder);
        Directory.CreateDirectory(folder);
        var name = $"{prefix}-{Guid.NewGuid():N}{ext}";
        await using (var stream = File.Create(Path.Combine(folder, name))) { await file.CopyToAsync(stream); }

        DeleteUpload(oldUrl, env);
        return ($"/uploads/{subfolder}/{name}", null);
    }

    public static void DeleteUpload(string? url, IWebHostEnvironment env)
    {
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("/uploads/")) return;
        var root = env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot");
        var uploads = Path.GetFullPath(Path.Combine(root, "uploads")) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, url.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
        if (full.StartsWith(uploads, StringComparison.Ordinal) && File.Exists(full)) { try { File.Delete(full); } catch { } }
    }
}
