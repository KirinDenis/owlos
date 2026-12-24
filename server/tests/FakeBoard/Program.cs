using Owlos.FakeBoard;
using Owlos.Protocol;

// FakeBoard "<setup line>" ["<setup line>" ...] [--mesh] [--seconds N] [--loss 0.1]
//
// One board per setup line (the line the panel shows once when a controller
// is added), each with a temperature, a humidity and a relay. With --mesh the
// first board is the gateway and the others are its children: their packets
// go through its session, as over ESP-NOW.

List<string> lines = new List<string>();
bool mesh = false;
int seconds = 0;
double loss = 0;
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--mesh":
            mesh = true;
            break;
        case "--seconds":
            seconds = int.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
            break;
        case "--loss":
            loss = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
            break;
        default:
            lines.Add(args[i]);
            break;
    }
}

if (lines.Count == 0)
{
    Console.Error.WriteLine("FakeBoard \"owl1 <host> <port> <id> <secret>\" [more lines] [--mesh] [--seconds N] [--loss 0.1]");
    return 2;
}

using CancellationTokenSource stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};
if (seconds > 0)
{
    stop.CancelAfter(TimeSpan.FromSeconds(seconds));
}

List<BoardClient> boards = new List<BoardClient>();
for (int i = 0; i < lines.Count; i++)
{
    SetupLine? line = SetupLine.Parse(lines[i]);
    if (line is null)
    {
        Console.Error.WriteLine($"not a setup line: {lines[i]}");
        return 2;
    }

    BoardSetup setup = BoardSetup.Esp32((byte)(i + 1));
    BoardClient board = mesh && i > 0
        ? boards[0].Child(line, setup)
        : new BoardClient(line, setup, await UdpWay.To(line.Host, line.Port), seed: i + 1);
    board.LossOut = loss;
    board.LossIn = loss;
    board.Declare("dht1", "state", ValueKind.Text, false, "", WireValue.OfText("ok"));
    board.Declare("dht1", "temperature", ValueKind.Float, false, "C", WireValue.OfFloat(21.5f));
    board.Declare("dht1", "humidity", ValueKind.Float, false, "%", WireValue.OfFloat(40f));
    board.Declare("relay1", "state", ValueKind.Text, false, "", WireValue.OfText("ok"));
    board.Declare("relay1", "on", ValueKind.Bool, true, "", WireValue.OfBool(false));
    string name = $"board {i + 1}" + (mesh && i > 0 ? " (child)" : "");
    board.Said += s => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {name}: {s}");
    boards.Add(board);
}

List<Task> runs = boards.Select(b => b.Run(stop.Token)).ToList();
Random weather = new Random(7);
try
{
    while (!stop.IsCancellationRequested)
    {
        await Task.Delay(TimeSpan.FromSeconds(3), stop.Token);
        foreach (BoardClient b in boards)
        {
            float t = b.Get("dht1", "temperature")?.Float ?? 21.5f;
            float h = b.Get("dht1", "humidity")?.Float ?? 40f;
            b.Set("dht1", "temperature", WireValue.OfFloat(MathF.Round(t + (float)(weather.NextDouble() - 0.5) * 0.4f, 1)));
            b.Set("dht1", "humidity", WireValue.OfFloat(MathF.Round(Math.Clamp(h + (float)(weather.NextDouble() - 0.5), 20f, 80f), 1)));
        }
    }
}
catch (OperationCanceledException)
{
    // Ctrl+C or the time is up
}

foreach (BoardClient b in boards)
{
    b.Leave();
}

await Task.WhenAny(Task.WhenAll(runs), Task.Delay(TimeSpan.FromSeconds(2)));
foreach (BoardClient b in boards)
{
    Console.WriteLine($"{b.Id:N}: {b.Welcomes} welcomes, {b.Reports} reports, {b.Pings} pings, {b.WishesTaken} wishes, " +
                      $"{b.WiringsTaken} wirings, {b.Sent} packets sent, {b.Retries} sent again");
    await b.DisposeAsync();
}

return 0;
