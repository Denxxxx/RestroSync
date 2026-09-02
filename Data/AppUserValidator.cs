using Microsoft.AspNetCore.Identity;
using RestroSync.Models;

namespace RestroSync.Data;

/// <summary>
/// Replacement for Identity's default user validator. The default validator calls
/// <see cref="UserManager{TUser}.FindByNameAsync"/> / <c>FindByEmailAsync</c> during
/// validation, which query the removed NormalizedUserName/NormalizedEmail columns and
/// would throw a query-translation exception. This validator only checks that the
/// username (which mirrors the email) is non-empty and uses allowed characters, and
/// that an email is present. Email uniqueness is enforced in ManageUsersController.
/// </summary>
public class AppUserValidator : UserValidator<ApplicationUser>
{
    public AppUserValidator(IdentityErrorDescriber errors)
        : base(errors)
    {
    }

    public override Task<IdentityResult> ValidateAsync(
        UserManager<ApplicationUser> manager, ApplicationUser user)
    {
        var errors = new List<IdentityError>();

        // Username mirrors email; verify it's non-empty and within allowed characters.
        var userName = user.UserName;
        if (string.IsNullOrWhiteSpace(userName) ||
            (manager.Options.User.AllowedUserNameCharacters != null &&
             userName.Any(c => !manager.Options.User.AllowedUserNameCharacters.Contains(c))))
        {
            errors.Add(Describer.InvalidUserName(userName));
        }

        if (string.IsNullOrWhiteSpace(user.Email))
        {
            errors.Add(Describer.InvalidEmail(user.Email));
        }

        return Task.FromResult(
            errors.Count > 0 ? IdentityResult.Failed(errors.ToArray()) : IdentityResult.Success);
    }
}
