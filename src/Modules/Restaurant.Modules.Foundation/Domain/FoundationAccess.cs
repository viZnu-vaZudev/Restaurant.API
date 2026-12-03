namespace Restaurant.Modules.Foundation.Domain;

public enum FoundationApp
{
    Portal,
    GlobalAdmin
}

public static class FoundationAccess
{
    public const string GlobalAdminRole = "GlobalAdmin";
    public const string PortalPermission = "portal.access";
    public const string MfaClaim = "urn:restaurant:foundation:mfa";

    public static bool TryParseApp(string? app, out FoundationApp result)
    {
        result = app == "globalAdmin" ? FoundationApp.GlobalAdmin : FoundationApp.Portal;
        return app is "portal" or "globalAdmin";
    }

    public static string LandingPath(this FoundationApp app) =>
        app == FoundationApp.GlobalAdmin ? "/global-admin/" : "/portal/";
}
