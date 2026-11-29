using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace MediClaim.Api;

/// <summary>
/// Rate limits protecting the public demo and the NVIDIA API quota. AI endpoints are limited per
/// signed-in user; login and register are limited per client IP to slow down password guessing.
/// Limits come from the "RateLimiting" configuration section.
/// </summary>
public static class RateLimitPolicies
{
    public const string Ai = "ai";
    public const string Upload = "upload";
    public const string Auth = "auth";

    public static IServiceCollection AddMediClaimRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("RateLimiting");
        var askPerMinute = section.GetValue("AskPerMinute", 20);
        var uploadPerMinute = section.GetValue("UploadPerMinute", 5);
        var authPerMinute = section.GetValue("AuthPerMinute", 10);

        return services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    context.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString();
                await context.HttpContext.Response.WriteAsync("Too many requests. Please wait and try again.", cancellationToken);
            };

            options.AddPolicy(Ai, context => PerMinute(UserKey(context), askPerMinute));
            options.AddPolicy(Upload, context => PerMinute(UserKey(context), uploadPerMinute));
            options.AddPolicy(Auth, context => PerMinute(IpKey(context), authPerMinute));
        });
    }

    private static RateLimitPartition<string> PerMinute(string key, int permits) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permits,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });

    private static string UserKey(HttpContext context) =>
        context.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } userId ? $"user:{userId}" : IpKey(context);

    private static string IpKey(HttpContext context) =>
        $"ip:{context.Connection.RemoteIpAddress}";
}
