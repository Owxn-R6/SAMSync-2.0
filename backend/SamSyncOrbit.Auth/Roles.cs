namespace SamSyncOrbit.Auth;

public static class Roles
{
    public const string Admin = "Admin";
    public const string Lead = "Lead";
    public const string Consultant = "Consultant";
    public const string Support = "Support";
    public const string Cjt = "CJT";
    public const string ReadOnly = "ReadOnly";

    public static readonly string[] All = [Admin, Lead, Consultant, Support, Cjt, ReadOnly];
}
