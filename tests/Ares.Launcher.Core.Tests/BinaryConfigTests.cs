using System.Text;
using Ares.Launcher.Core.Config;

namespace Ares.Launcher.Core.Tests;

public sealed class BinaryConfigTests
{
    private const string Origin = "http://127.0.0.1:18080";
    private const string SettingsFile = "C:/Users/Zoë/AppData/Local/PioneerGame/Saved/Config/WindowsClient/GameUserSettings.ini";

    private static readonly string[] s_branches =
        ["Engine", "Game", "Input", "DeviceProfiles", "GameUserSettings", "Scalability", "RuntimeOptions", "InstallBundle", "Hardware", "GameplayTags"];

    [Fact]
    public void The_game_reads_the_players_settings_and_may_save_them()
    {
        const string Saved = """
            ;METADATA=(Diff=true, UseCommands=true)
            [ScalabilityGroups]
            sg.ShadowQuality=1

            [Internationalization]
            Culture=pt-BR
            ShouldUseLocalizedNumericInput=False

            [/Script/Some.Settings]
            Steps=1.5
            Steps=2.5
            Name="Zoë"
            """;

        BinaryConfig.ParseResult config = BinaryConfig.Parse(BinaryConfig.KeepUserSettings(Bootstrap(), SettingsFile, Saved));

        Assert.False(config.IsTemporary);
        Assert.Equal(SettingsFile, config.UserSettingsFile);
        Assert.Equal(
            [
                "[SectionsToSave] bCanSaveAllSections=false",
                "[Internationalization] Culture=pt-BR",
                "[Internationalization] ShouldUseLocalizedNumericInput=False",
                "[ScalabilityGroups] sg.ShadowQuality=1",
                "[/Script/Some.Settings] Steps=1.5",
                "[/Script/Some.Settings] Steps=2.5",
                "[/Script/Some.Settings] Name=Zoë",
            ],
            config.Values.Where(v => v is { Branch: "GameUserSettings", Layer: "memory" }).Select(v => $"[{v.Section}] {v.Key}={v.Text}"));
    }

    [Fact]
    public void The_game_may_save_settings_when_there_are_none_yet()
    {
        byte[] bootstrap = Bootstrap();

        BinaryConfig.ParseResult config = BinaryConfig.Parse(BinaryConfig.KeepUserSettings(bootstrap, SettingsFile, ""));

        Assert.False(config.IsTemporary);
        Assert.Equal(SettingsFile, config.UserSettingsFile);
        Assert.Equal(BinaryConfig.Parse(bootstrap).Values.Select(v => v.Text), config.Values.Select(v => v.Text));
    }

    /// <summary>The bootstrap file made from a small config laid out like the game's.</summary>
    private static byte[] Bootstrap()
    {
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        writer.Write(0); // custom branches
        foreach (string branch in s_branches)
        {
            writer.Write(1);
            File(branch);
            writer.Write(0); // hierarchy
            writer.Write(0);
            File(branch);
            File(branch);
            Text(branch);
            Text(""); // the file it is saved in
        }

        writer.Write(0);
        writer.Write(1);
        writer.Write((byte)1); // temporary, as in the game's config
        Text("WindowsClient");
        writer.Write(0);
        writer.Write(0);
        writer.Write(0); // trailer
        return BinaryConfig.BuildBootstrap(stream.ToArray(), Origin, Origin, "launch key");

        void File(string branch)
        {
            (string Name, (string, string)[] Values)[] sections = branch switch
            {
                "Engine" => [("EmbarkOnline", [("Endpoint", "a"), ("OpenApiUrl", "b"), ("ClientSecret", "c")])],
                "GameUserSettings" => [("SectionsToSave", [("bCanSaveAllSections", "false")]), ("Internationalization", [("ShouldUseLocalizedNumericInput", "True")])],
                _ => [],
            };
            writer.Write(sections.Length);
            foreach ((string name, (string, string)[] values) in sections)
            {
                Text(name);
                writer.Write(values.Length);
                foreach ((string key, string text) in values)
                {
                    Text(key);
                    Text(text);
                }

                writer.Write(0);
            }

            writer.Write(1);
            writer.Write(0);
            writer.Write(0);
            Text("None");
            Text("");
            writer.Write(0);
        }

        void Text(string text)
        {
            writer.Write(text.Length + 1);
            writer.Write(Encoding.ASCII.GetBytes(text + "\0"));
        }
    }
}
