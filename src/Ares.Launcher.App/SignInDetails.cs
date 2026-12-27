namespace Ares.Launcher.App;

/// <summary>What the player entered in the sign-in dialog.</summary>
public readonly record struct SignInDetails(string Account, string Password, bool Remember);

/// <summary>What the player entered when creating a new account in the sign-in dialog.</summary>
public readonly record struct RegisterDetails(string Account, string Password, string? InviteCode, bool Remember);
