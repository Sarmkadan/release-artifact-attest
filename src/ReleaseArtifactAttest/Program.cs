using ReleaseArtifactAttest;

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};

return new AttestCli(Console.Out, Console.Error).Run(args, cancellation.Token);
