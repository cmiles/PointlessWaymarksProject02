using System.Text;
using CliWrap;
using CliWrap.Buffered;
using Spectre.Console;

namespace PwMapLayers.Services;

public class DockerRunner
{
    public static async Task<bool> IsDockerAvailableAsync(CancellationToken ct = default)
    {
        try
        {
            var result = await Cli.Wrap("docker")
                .WithArguments("info")
                .WithValidation(CommandResultValidation.None)
                .ExecuteBufferedAsync(ct);
            return result.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<bool> ImageExistsAsync(string imageName, CancellationToken ct = default)
    {
        try
        {
            var result = await Cli.Wrap("docker")
                .WithArguments(["image", "inspect", imageName])
                .WithValidation(CommandResultValidation.None)
                .ExecuteBufferedAsync(ct);
            return result.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<bool> PullImageAsync(string imageName, CancellationToken ct = default)
    {
        AnsiConsole.MarkupLine($"[cyan]Pulling docker image:[/] [yellow]{imageName}[/]...");
        try
        {
            var result = await Cli.Wrap("docker")
                .WithArguments(["pull", imageName])
                .WithStandardOutputPipe(PipeTarget.ToDelegate(line => AnsiConsole.MarkupLine($"[grey]  docker:[/] {Markup.Escape(line)}")))
                .WithStandardErrorPipe(PipeTarget.ToDelegate(line => AnsiConsole.MarkupLine($"[grey]  docker:[/] {Markup.Escape(line)}")))
                .WithValidation(CommandResultValidation.None)
                .ExecuteAsync(ct);
            return result.ExitCode == 0;
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]Failed to pull image:[/] {Markup.Escape(ex.Message)}");
            return false;
        }
    }

    public static async Task<CommandResult> RunContainerAsync(
        string[] dockerArgs,
        Action<string>? onStdOut = null,
        Action<string>? onStdErr = null,
        CancellationToken ct = default)
    {
        var cmd = Cli.Wrap("docker")
            .WithArguments(dockerArgs)
            .WithValidation(CommandResultValidation.None);

        if (onStdOut != null)
        {
            cmd = cmd.WithStandardOutputPipe(PipeTarget.ToDelegate(onStdOut));
        }

        if (onStdErr != null)
        {
            cmd = cmd.WithStandardErrorPipe(PipeTarget.ToDelegate(onStdErr));
        }

        return await cmd.ExecuteAsync(ct);
    }
}
