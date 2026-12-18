namespace Ares.Launcher.App;

/// <summary>The launcher's command line: flags and options followed by a value.</summary>
internal sealed class CommandLine(string[] arguments)
{
    public bool Has(string flag) => arguments.Contains(flag);

    /// <summary>The value after <paramref name="option"/>, or null when it is not given.</summary>
    public string? Value(string option)
    {
        int index = Array.IndexOf(arguments, option);
        return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
    }

    /// <summary>The arguments without <paramref name="options"/> and their values.</summary>
    public string[] Without(params string[] options)
    {
        List<string> rest = [];
        for (int i = 0; i < arguments.Length; i++)
        {
            if (options.Contains(arguments[i]))
            {
                i++;
                continue;
            }

            rest.Add(arguments[i]);
        }

        return [.. rest];
    }
}
