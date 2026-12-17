namespace ST.SharedKernel.Features.IAM.Users;

/// <summary>Staff directory permission and limits shared by the API and UI clients.</summary>
public static class StaffDirectory
{
    public const string SearchPermission = "staff-directory.search";
    public const int MaxSearchResults = 20;
}
