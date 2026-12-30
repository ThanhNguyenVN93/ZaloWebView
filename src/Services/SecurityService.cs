using System.Security.Cryptography;
using System.Text;
using ZaloWebView.Models;

namespace ZaloWebView.Services;

public static class SecurityService
{
    private static readonly string[] AllowedHosts =
    {
        "chat.zalo.me",
        "id.zalo.me",
        "accounts.zalo.me",
        "zalo.me",
        "zdn.vn",
        "zadn.vn"
    };

    public static bool IsTrustedZaloUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) return false;

        string host = uri.Host.ToLowerInvariant();
        return AllowedHosts.Any(allowed => host == allowed || host.EndsWith("." + allowed, StringComparison.Ordinal));
    }

    public static bool HasPin(AppConfig config)
        => !string.IsNullOrWhiteSpace(config.PinHash) && !string.IsNullOrWhiteSpace(config.PinSalt);

    public static void SetPin(AppConfig config, string? newPin)
    {
        if (string.IsNullOrWhiteSpace(newPin))
        {
            config.PinHash = null;
            config.PinSalt = null;
            FeatureLogger.Info("security", "PIN protection cleared.");
            return;
        }

        byte[] saltBytes = RandomNumberGenerator.GetBytes(16);
        string salt = Convert.ToBase64String(saltBytes);
        string hash = ComputeHash(newPin.Trim(), salt);

        config.PinSalt = salt;
        config.PinHash = hash;
        FeatureLogger.Info("security", "PIN protection updated.");
    }

    public static bool VerifyPin(AppConfig config, string inputPin)
    {
        if (!HasPin(config)) return true;
        string computed = ComputeHash(inputPin.Trim(), config.PinSalt!);
        bool ok = CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(computed),
            Encoding.UTF8.GetBytes(config.PinHash!));

        if (ok)
            FeatureLogger.Info("security", "Screen unlocked with PIN.");
        else
            FeatureLogger.Warn("security", "Failed PIN unlock attempt.");

        return ok;
    }

    private static string ComputeHash(string pin, string salt)
    {
        byte[] input = Encoding.UTF8.GetBytes($"{salt}:{pin}");
        byte[] digest = SHA256.HashData(input);
        return Convert.ToBase64String(digest);
    }
}
