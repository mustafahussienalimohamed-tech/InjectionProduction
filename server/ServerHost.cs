using System.Security.Claims;
using System.Threading.RateLimiting;
using Injection;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

namespace Injection;

public static class ServerHost
{
    /// <summary>True when no database exists yet, so the caller must supply an admin password.</summary>
    public static bool NeedsAdminPassword(string dataDir) => !File.Exists(Path.Combine(dataDir, "database.json"));

    public static WebApplication Create(string[] args, string? adminPassword, string? dataDir = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            // Lets a published build find wwwroot when started from another folder.
            ContentRootPath = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot")) ? AppContext.BaseDirectory : null
        });
        dataDir ??= builder.Configuration["DataDir"] ?? Path.Combine(builder.Environment.ContentRootPath, "data");
        var store = new Store(dataDir);
        var hasher = new PasswordHasher<User>();
        store.Write(db => { Catalog.Migrate(db); return true; });

        builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 10 * 1024 * 1024);
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
        {
            o.Cookie.Name = "injection";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.ExpireTimeSpan = TimeSpan.FromHours(10);
            o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
            // Disabling a user or changing role/password ends existing sessions immediately.
            o.Events.OnValidatePrincipal = async c =>
            {
                var name = c.Principal?.Identity?.Name;
                var stamp = c.Principal?.FindFirstValue("stamp");
                if (!store.Read(db => db.Users.Any(u => u.Name == name && u.Stamp == stamp && !u.Disabled)))
                {
                    c.RejectPrincipal();
                    await c.HttpContext.SignOutAsync();
                }
            };
        });
        builder.Services.AddAuthorization();
        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = 429;
            o.AddPolicy("login", c => RateLimitPartition.GetFixedWindowLimiter(
                c.Connection.RemoteIpAddress?.ToString() ?? "?",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("LoginPerMinute", 15), Window = TimeSpan.FromMinutes(1) }));
        });

        var app = builder.Build();

        if (store.Read(db => db.Users.Count) == 0)
        {
            if (adminPassword is null || adminPassword.Length < 12)
            {
                store.Dispose();
                throw new InvalidOperationException("First run: an admin password of 12+ characters is required.");
            }
            var password = adminPassword;
            store.Write(db =>
            {
                var admin = new User { Name = "admin", Role = Roles.Admin };
                admin.Hash = hasher.HashPassword(admin, password);
                db.Users.Add(admin);
                Store.Log(db, "system", "admin-created");
                return true;
            });
        }

        app.UseForwardedHeaders(new ForwardedHeadersOptions
        {
            // Trusted only from loopback (the default), i.e. a TLS proxy on the same machine.
            ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto
        });
        app.Use(async (c, next) =>
        {
            var h = c.Response.Headers;
            h["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
            h["X-Content-Type-Options"] = "nosniff";
            h["Referrer-Policy"] = "no-referrer";
            if (c.Request.Path.StartsWithSegments("/api")) h.CacheControl = "no-store";
            // A custom header cannot be sent cross-site without a CORS grant, which we never give.
            if (c.Request.Path.StartsWithSegments("/api") && !HttpMethods.IsGet(c.Request.Method) && c.Request.Headers["X-App"] != "1")
            {
                c.Response.StatusCode = 400;
                return;
            }
            try { await next(); }
            catch (ApiError e)
            {
                c.Response.StatusCode = e.Status;
                await c.Response.WriteAsJsonAsync(new { error = e.Message });
            }
            catch (BadHttpRequestException e)
            {
                c.Response.StatusCode = e.StatusCode;
                await c.Response.WriteAsJsonAsync(new { error = "بيانات الطلب غير صحيحة" });
            }
        });
        app.UseDefaultFiles();
        app.UseStaticFiles();
        app.UseRouting();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();

        Api.Map(app, store, hasher);
        app.Lifetime.ApplicationStopped.Register(store.Dispose);
        return app;

    }
}
