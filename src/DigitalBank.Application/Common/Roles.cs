namespace DigitalBank.Application.Common;

public static class Roles
{
    public const string Customer = "Customer";
    public const string Employee = "Employee";
    public const string Admin = "Admin";

    public static readonly string[] All = [Customer, Employee, Admin];
}

public static class Policies
{
    public const string Customer = "CustomerOnly";
    public const string Staff = "Staff";   // Employee or Admin
    public const string Admin = "AdminOnly";
}

public static class CurrentUserExtensions
{
    public static bool IsStaff(this Abstractions.ICurrentUser user) => user.IsInRole(Roles.Employee) || user.IsInRole(Roles.Admin);
}
