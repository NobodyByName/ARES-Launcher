namespace Ares.Launcher.App;

/// <summary>What the player entered in the sign-in dialog.</summary>
public readonly record struct SignInDetails(string Account, string Password, bool Remember);
