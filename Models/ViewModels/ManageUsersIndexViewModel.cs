namespace RestroSync.Models.ViewModels;

/// <summary>Data for the Manage Users page: the user table plus the create-user form.</summary>
public class ManageUsersIndexViewModel
{
    public List<UserListItem> Users { get; set; } = new();

    public CreateUserViewModel NewUser { get; set; } = new();
}
