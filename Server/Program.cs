using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Challengers;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

var cards = JsonSerializer.Deserialize<List<Card>>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "cards.json")));
var inbox = Channel.CreateUnbounded<(Player P, MsgType Type, byte[] Json)>();
var players = new List<Player>();
var table = new List<Player>();
var bouts = new List<Bout>();
var schedule = Rules.Schedule;
int[] trophyFans = [2, 3, 4, 5, 6, 8, 10];
string[] extra = ["castle", "film", "fair", "haunt", "space", "ship"];
var excluded = extra[Random.Shared.Next(extra.Length)];
var decks = new[] { "A", "B", "C" }.ToDictionary(l => l, l => cards.Where(c => c.Level == l && c.Set != excluded)
    .SelectMany(c => Enumerable.Repeat(c, c.Copies)).OrderBy(_ => Random.Shared.Next()).ToList());
List<Card> StartDeck() => cards.Where(c => c.Level == "S").SelectMany(c => Enumerable.Repeat(c, c.Copies)).ToList();

int want = 0, round = -1, boutId = 0;
var listener = new TcpListener(IPAddress.Loopback, 5555);
listener.Start();
Console.WriteLine("Сервер слушает 127.0.0.1:5555");
EnsureWindows(1);
_ = Task.Run(async () =>
{
    while (true)
    {
        var p = new Player { Link = new Connection(await listener.AcceptTcpClientAsync()) };
        _ = Task.Run(async () =>
        {
            try { while (true) { var (t, j) = await p.Link.ReceiveAsync(); inbox.Writer.TryWrite((p, t, j)); } }
            catch (Exception e) { Console.WriteLine($"Отключение: {e.Message}"); }
            inbox.Writer.TryWrite((p, MsgType.Disconnected, []));
        });
    }
});

await foreach (var (p, type, json) in inbox.Reader.ReadAllAsync())
{
    try
    {
        if (type == MsgType.Reveal) await OnReveal(p);
        else if (type == MsgType.Answer) await OnAnswer(p, json);
        else if (type == MsgType.Join && round < 0 && !players.Contains(p))
        {
            var d = JsonSerializer.Deserialize<JoinDto>(json);
            if (want == 0) { want = Math.Clamp(d.Players, 2, 8); EnsureWindows(want); }
            if (players.Count == want || string.IsNullOrWhiteSpace(d.Nick) || !System.Net.Mail.MailAddress.TryCreate(d.Email?.Trim(), out _) || players.Any(x => x.Nick == d.Nick))
            { await Send(p, MsgType.Error, new TextDto("Ник занят, неверная почта или стол полон")); continue; }
            (p.Nick, p.Email, p.Deck) = (d.Nick, d.Email, StartDeck());
            players.Add(p);
            await Lobby();
            if (players.Count == want)
            {
                table.AddRange(players);
                if (want % 2 == 1) table.Add(new Player { Nick = "Робот", IsBot = true, Deck = StartDeck() });
                DealSchedules();
                await NextRound();
            }
        }
        else if (!players.Contains(p)) continue;
        else if (type == MsgType.Disconnected)
        {
            p.Gone = true;
            if (round < 0) players.Remove(p); else p.Ready = true;
            await Lobby();
            foreach (var open in bouts.Where(x => !x.Done)) { if (open.D.Pending != null) await After(open); else Schedule(open); }
            if (round is >= 0 and < 7 && bouts.Count == 0 && players.All(x => x.Ready)) await PlayRound();
        }
        else if (round is < 0 or > 6 || p.Ready) continue;
        else if (type == MsgType.Pick)
        {
            var d = JsonSerializer.Deserialize<PickDto>(json);
            if (d.Index < 0)
            {
                if (p.Level == null && schedule[round].Item2.Contains(d.Level)) Deal(p, d.Level);
            }
            else if (d.Level == p.Level && d.Index < p.Offer.Count && p.Picks > 0)
            {
                var card = p.Offer[d.Index];
                p.Offer.RemoveAt(d.Index);
                if (card.Fx == "pick_fan") p.Fans += card.N;
                if (card.Fx == "pick_swap")
                {
                    var drop = d.Remove.Distinct().Where(i => i >= 0 && i < p.Deck.Count && Match.Is(p.Deck[i], card.Arg)).OrderDescending().ToList();
                    if (drop.Count == card.N) { foreach (var i in drop) p.Deck.RemoveAt(i); p.Picks++; }
                }
                p.Deck.Add(card);
                if (--p.Picks == 0) Return(p);
            }
            await SendOffer(p);
        }
        else if (type == MsgType.Reroll && p.CanReroll && p.Level != null && p.Picks > 0)
        {
            var idx = JsonSerializer.Deserialize<RerollDto>(json).Indices.Distinct().Where(i => i >= 0 && i < p.Offer.Count).ToList();
            if (idx.Count == 0) idx = Enumerable.Range(0, p.Offer.Count).ToList();
            var fresh = Take(p.Level, idx.Count);
            for (int j = 0; j < fresh.Count; j++) { decks[p.Level].Add(p.Offer[idx[j]]); p.Offer[idx[j]] = fresh[j]; }
            p.CanReroll = false;
            await SendOffer(p);
        }
        else if (type == MsgType.Ready && p.Level != null && p.Picks == 0)
        {
            foreach (var i in JsonSerializer.Deserialize<ReadyDto>(json).Remove.Distinct().OrderDescending())
                if (i >= 0 && i < p.Deck.Count && p.Deck.Count > 1)
                {
                    if (p.Deck[i].Level != "S") decks[p.Deck[i].Level].Add(p.Deck[i]);
                    p.Deck.RemoveAt(i);
                }
            p.Ready = true;
            await Lobby();
            if (players.All(x => x.Ready)) await PlayRound();
        }
    }
    catch (Exception e) { Console.WriteLine($"Ошибка сообщения: {e.Message}"); }
}

void EnsureWindows(int total)
{
    var here = new DirectoryInfo(AppContext.BaseDirectory);
    var bin = Path.Combine(here.Parent.Parent.Parent.Parent.FullName, "Client", "bin", here.Parent.Name);
    var exe = Directory.Exists(bin) ? Directory.GetFiles(bin, "Client.exe", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTime).FirstOrDefault() : null;
    int running = Process.GetProcessesByName("Client").Length;
    if (running >= total) return;
    if (exe == null) { Console.WriteLine($"Client.exe не найден в {bin}. Соберите всё решение."); return; }
    for (int i = running; i < total; i++) Process.Start(exe, $"Игрок{i + 1}");
}

async Task Send(Player p, MsgType t, object body)
{
    if (p.Gone || p.IsBot) return;
    try { await p.Link.SendAsync(t, body); } catch (IOException) { p.Gone = true; }
}
async Task All(MsgType t, object body) { foreach (var p in players) await Send(p, t, body); }
Task Lobby() => All(MsgType.Lobby, players.Select(p => new PlayerDto(p.Nick, p.Email, p.Fans, p.Trophies, p.Ready)).ToArray());

List<Card> Take(string level, int n)
{
    var r = decks[level].Take(n).ToList();
    decks[level].RemoveRange(0, r.Count);
    return r;
}
void Return(Player p) { if (p.Level != null) decks[p.Level].AddRange(p.Offer); p.Offer = new(); }
void Deal(Player p, string level)
{
    p.Level = level;
    p.Offer = Take(level, 5);
    p.Picks = Math.Min(Rules.Picks(round, level), p.Offer.Count);
}
Task SendOffer(Player p) => Send(p, MsgType.Offer, new OfferDto(round + 1, schedule[round].Item2, p.Picks, p.Level,
    p.Offer.Select(c => c.Id).ToArray(), p.Deck.Select(c => c.Id).ToArray(), p.CanReroll, p.Sched.Img, p.Sched.Parks));

async Task NextRound()
{
    round++;
    bouts.Clear();
    foreach (var p in players)
    {
        (p.Ready, p.CanReroll, p.Level, p.Picks, p.Offer) = (p.Gone, true, null, 0, new());
        await SendOffer(p);
    }
    await Lobby();
    if (players.All(x => x.Ready)) await PlayRound();
}

List<Player> Ring(int r)
{
    var rest = table.Skip(1).ToList();
    int sh = r % (table.Count - 1);
    return new[] { table[0] }.Concat(rest.Skip(sh)).Concat(rest.Take(sh)).ToList();
}

void DealSchedules()
{
    var all = JsonSerializer.Deserialize<List<SchedCard>>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "schedules.json")));
    int bucket = (players.Count - 1) / 2;
    var set = all.Where(c => c.Counts[bucket] && !c.Filler).OrderBy(_ => Random.Shared.Next()).Take(table.Count).ToList();
    set.AddRange(all.Where(c => c.Filler).OrderBy(_ => Random.Shared.Next()).Take(table.Count - set.Count));
    var order = set.OrderBy(_ => Random.Shared.Next()).ToList();
    for (int i = 0; i < table.Count; i++) table[i].Sched = order[i];
}

List<(Player A, Player B, int Park)> Pairs(int r)
{
    var groups = table.GroupBy(p => p.Sched.Parks[r]).ToList();
    if (groups.All(g => g.Count() == 2)) return groups.Select(g => (g.First(), g.Last(), g.Key)).ToList();
    var ring = Ring(r);
    return Enumerable.Range(0, table.Count / 2).Select(i => (ring[i], ring[table.Count - 1 - i], i % 4)).ToList();
}

async Task PlayRound()
{
    foreach (var (a, b, park) in Pairs(round)) await StartBout(a, b, park);
}

async Task StartBout(Player a, Player b, int park)
{
    Player[] pair = [a, b];
    var sides = pair.Select(p => new Side { Deck = p.Deck.OrderBy(_ => Random.Shared.Next()).ToList(), Trophies = p.Trophies, Pool = l => Take(l, 1).FirstOrDefault() }).ToArray();
    int first = a.LastTrophy == b.LastTrophy ? Random.Shared.Next(2) : a.LastTrophy > b.LastTrophy ? 0 : 1;
    var bout = new Bout { P = pair, D = new Match.Duel(sides, [a.Nick, b.Nick], first), Id = ++boutId, Park = park };
    bouts.Add(bout);
    await Notify(bout, []);
    Schedule(bout);
}

Task Notify(Bout b, Step[] steps)
{
    var dto = new MatchDto(b.Id, b.P[0].Nick, b.P[1].Nick, steps, b.D.Winner >= 0 || b.D.Pending != null ? null : b.P[b.D.Active].Nick, b.Park);
    var to = round == 7 ? players : b.P.ToList();
    return Task.WhenAll(to.Select(p => Send(p, MsgType.Match, dto)));
}

void Schedule(Bout b)
{
    if (b.Done) return;
    var who = b.P[b.D.Active];
    if (who.IsBot || who.Gone)
        _ = Task.Delay(800).ContinueWith(_ => inbox.Writer.TryWrite((who, MsgType.Reveal, [])));
}

async Task OnReveal(Player p)
{
    var b = bouts.FirstOrDefault(x => !x.Done && x.D.Pending == null && x.P[x.D.Active] == p);
    if (b == null) return;
    await Notify(b, b.D.Reveal());
    await After(b);
}

async Task OnAnswer(Player p, byte[] json)
{
    var b = bouts.FirstOrDefault(x => !x.Done && x.D.Pending != null && x.P[x.D.Pending.Side] == p);
    if (b == null) return;
    await Notify(b, b.D.Resolve(JsonSerializer.Deserialize<AnswerDto>(json).Indices));
    await After(b);
}

async Task After(Bout b)
{
    while (b.D.Pending != null)
    {
        var q = b.D.Pending;
        var owner = b.P[q.Side];
        if (!owner.IsBot && !owner.Gone)
        {
            await Send(owner, MsgType.Choose, new ChooseDto(q.Title, q.Cards, q.Min, q.Max, q.Ordered));
            return;
        }
        await Notify(b, b.D.Resolve(null));
    }
    if (b.D.Winner < 0) { Schedule(b); return; }
    b.Done = true;
    for (int i = 0; i < 2; i++)
    {
        b.P[i].Fans += b.D.S[i].Fans;
        b.P[i].Deck.AddRange(b.D.S[i].Gained);
        foreach (var c in b.D.S[i].Removed) b.P[i].Deck.Remove(c);
    }
    var w = b.P[b.D.Winner];
    if (round == 7) { await All(MsgType.GameOver, new TextDto(w.Nick)); return; }
    if (!w.IsBot) { w.Trophies++; w.LastTrophy = round + 1; w.Fans += trophyFans[round]; }
    await Lobby();
    if (bouts.All(x => x.Done)) await EndRound();
}

async Task EndRound()
{
    var rank = players.OrderByDescending(p => p.Fans).ThenByDescending(p => p.Trophies).ThenByDescending(p => p.LastTrophy).ToList();
    await All(MsgType.Standings, new TextDto($"Раунд {round + 1}: " + string.Join(", ", rank.Select(p => $"{p.Nick} {p.Fans}★"))));
    if (players.Count == 2)
    {
        if (rank[0].Fans - rank[1].Fans >= 11 || round == 6) { await All(MsgType.GameOver, new TextDto(rank[0].Nick)); return; }
    }
    else if (round == 6)
    {
        round = 7;
        bouts.Clear();
        await Lobby();
        await StartBout(rank[0], rank[1], Random.Shared.Next(4));
        return;
    }
    await NextRound();
}

record SchedCard(int Img, bool[] Counts, bool Filler, int[] Parks);

class Bout { public Player[] P; public Match.Duel D; public int Id, Park; public bool Done; }

class Player
{
    public Connection Link;
    public string Nick, Email, Level;
    public int Fans, Trophies, LastTrophy, Picks;
    public SchedCard Sched;
    public bool Ready, Gone, CanReroll, IsBot;
    public List<Card> Deck = new(), Offer = new();
}
