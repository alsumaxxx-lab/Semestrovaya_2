using System.Net.Sockets;
using System.Text.Json;

namespace Challengers;

public class MainPage : ContentPage
{
    readonly Dictionary<int, Card> cards;
    Connection link;
    readonly Entry nick = new() { WidthRequest = 140 }, mail = new() { WidthRequest = 210, Placeholder = "Введите вашу почту", Keyboard = Keyboard.Email };
    readonly Stepper count = new() { Minimum = 2, Maximum = 8, Value = 4, Increment = 1 };
    readonly Label countText = new() { TextColor = Colors.White, VerticalOptions = LayoutOptions.Center };
    readonly List<CheckBox> swap = new();
    readonly Button turn = Btn("Открыть карту"), join = Btn("Играть"), reroll = Btn("Сменить карты"), ready = Btn("Готов к матчу");
    readonly Label info = new() { VerticalOptions = LayoutOptions.Center, TextColor = Colors.White };
    readonly VerticalStackLayout players = new() { Spacing = 4 }, deck = new();
    readonly HorizontalStackLayout offer = new() { Spacing = 8 };
    readonly Arena arena = new();
    Grid page, side;
    ScrollView offerScroll;
    readonly Grid overlay = new() { IsVisible = false, BackgroundColor = Color.FromRgba(0, 0, 0, 225) };
    readonly Image bigImg = new() { HeightRequest = 520 };
    readonly Label bigText = new() { TextColor = Colors.White, FontSize = 17, HorizontalTextAlignment = TextAlignment.Center, Margin = new(30, 0) };
    readonly Grid chooseOverlay = new() { IsVisible = false, BackgroundColor = Color.FromRgba(0, 0, 0, 230), ZIndex = 50 };
    readonly Label chooseTitle = new() { TextColor = Colors.White, FontSize = 18, HorizontalTextAlignment = TextAlignment.Center, Margin = new(20, 0) };
    readonly HorizontalStackLayout chooseRow = new() { Spacing = 8, HorizontalOptions = LayoutOptions.Center };
    readonly Button chooseOk = Btn("Подтвердить");
    readonly List<int> chooseSel = new();
    ChooseDto choosePending;
    readonly Label hud = new() { TextColor = Colors.White, FontSize = 13, HorizontalTextAlignment = TextAlignment.End, BackgroundColor = Color.FromRgba(0, 0, 0, 120), Padding = 6, Text = "★ фанаты  🏆 трофеи" };
    readonly VerticalStackLayout scheduleBox = new() { Spacing = 2 };
    static readonly string[] ParkIcon = ["🍃", "🌸", "🍄", "🌰"], ParkColor = ["#2e8b57", "#8e44ad", "#c0392b", "#d49a00"];
    bool matchMode;
    string champion;

    static Button Btn(string text) => new() { Text = text, BackgroundColor = Color.FromArgb("#ffb400"), TextColor = Colors.Black, Margin = 4 };

    public MainPage(string name)
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "cards.json"));
        cards = JsonSerializer.Deserialize<List<Card>>(json).ToDictionary(c => c.Id);
        nick.Text = name;
        reroll.IsEnabled = ready.IsEnabled = false;
        BackgroundColor = Color.FromArgb("#173b2e");

        var bar = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, AlignItems = Microsoft.Maui.Layouts.FlexAlignItems.Center };
        count.ValueChanged += (_, _) => countText.Text = $"Игроков: {count.Value}";
        countText.Text = "Игроков: 4";
        turn.IsEnabled = false;
        foreach (var v in new View[] { nick, mail, countText, count, join, reroll, ready, turn, info }) bar.Children.Add(v);
        side = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star) }, RowSpacing = 8 };
        side.Add(scheduleBox, 0, 0);
        side.Add(new Label { Text = "Колода (отметьте, что удалить)", TextColor = Colors.White }, 0, 1);
        side.Add(new ScrollView { Content = deck }, 0, 2);
        page = new Grid
        {
            Padding = 8, RowSpacing = 8, ColumnSpacing = 8,
            RowDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(200) },
            ColumnDefinitions = { new(GridLength.Star), new(270) }
        };
        var topGrid = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        topGrid.Add(bar, 0, 0);
        topGrid.Add(hud, 1, 0);
        page.Add(topGrid, 0, 0);
        page.SetColumnSpan(topGrid, 2);
        page.Add(arena, 0, 1);
        page.Add(side, 1, 1);
        page.SetRowSpan(side, 2);
        offerScroll = new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = offer };
        page.Add(offerScroll, 0, 2);
        overlay.Add(new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Spacing = 10, Children = { bigImg, bigText,
            new Label { Text = "Нажмите, чтобы закрыть", TextColor = Colors.Gray, HorizontalTextAlignment = TextAlignment.Center } } });
        var close = new TapGestureRecognizer();
        close.Tapped += (_, _) => overlay.IsVisible = false;
        overlay.GestureRecognizers.Add(close);
        arena.Describe = id => $"{cards[id].Name} ({cards[id].Str}), уровень {cards[id].Level}\n{CardInfo.Describe(cards[id])}";
        chooseOverlay.Add(new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Spacing = 14, Children = { chooseTitle,
            new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = chooseRow, HorizontalOptions = LayoutOptions.Center }, chooseOk } });
        chooseOk.Clicked += async (_, _) =>
        {
            chooseOverlay.IsVisible = false;
            await Send(MsgType.Answer, new AnswerDto(chooseSel.ToArray()));
        };
        arena.Idle += ShowChoose;
        Content = new Grid { Children = { page, overlay, chooseOverlay } };
        SizeChanged += (_, _) => ApplyLayout();
        arena.Me = name;

        arena.Idle += ShowChampion;
        join.Clicked += async (_, _) => await Connect();
        reroll.Clicked += async (_, _) => await Send(MsgType.Reroll, new RerollDto(swap.Select((c, i) => c.IsChecked ? i : -1).Where(i => i >= 0).ToArray()));
        turn.Clicked += async (_, _) => { turn.IsEnabled = false; await Send(MsgType.Reveal, new { }); };
        ready.Clicked += async (_, _) =>
        {
            ready.IsEnabled = reroll.IsEnabled = false;
            await Send(MsgType.Ready, new ReadyDto(Checked()));
        };
    }

    void ApplyLayout()
    {
        side.IsVisible = offerScroll.IsVisible = !matchMode;
        page.ColumnDefinitions[1].Width = matchMode ? 0 : Width < 900 ? 190 : 270;
        page.RowDefinitions[2].Height = matchMode ? 0 : Height < 700 ? 200 : 270;
        Grid.SetColumnSpan(arena, matchMode ? 2 : 1);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (Environment.GetCommandLineArgs().Contains("auto")) await Connect();
    }

    void ShowChoose()
    {
        if (choosePending == null || arena.Busy) return;
        var c = choosePending;
        choosePending = null;
        chooseSel.Clear();
        var cells = new List<Grid>();
        var marks = new List<Label>();
        chooseTitle.Text = $"{c.Title}\nВыберите: {(c.Min == c.Max ? c.Min.ToString() : $"от {c.Min} до {c.Max}")}{(c.Ordered ? " (по порядку, первая — сверху)" : "")}";
        chooseRow.Children.Clear();
        void Refresh()
        {
            for (int i = 0; i < cells.Count; i++)
            {
                int k = chooseSel.IndexOf(i);
                marks[i].IsVisible = k >= 0;
                marks[i].Text = c.Ordered ? (k + 1).ToString() : "✔";
                cells[i].BackgroundColor = k < 0 ? Colors.Transparent : Color.FromArgb("#ffb400");
            }
            chooseOk.IsEnabled = chooseSel.Count >= c.Min && chooseSel.Count <= c.Max;
        }
        for (int i = 0; i < c.Cards.Length; i++)
        {
            int idx = i;
            var mark = new Label { FontSize = 24, TextColor = Colors.Black, BackgroundColor = Colors.White, HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Start, Padding = 4, IsVisible = false };
            var cell = new Grid { Padding = 4, Children = { new Image { Source = ImageSource.FromFile(Arena.Asset(c.Cards[i].ToString())), WidthRequest = 170 }, mark } };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                if (!chooseSel.Remove(idx))
                {
                    if (c.Max == 1) chooseSel.Clear();
                    if (chooseSel.Count < c.Max) chooseSel.Add(idx);
                }
                Refresh();
            };
            cell.GestureRecognizers.Add(tap);
            cells.Add(cell);
            marks.Add(mark);
            chooseRow.Children.Add(cell);
        }
        Refresh();
        chooseOverlay.IsVisible = true;
    }

    void BuildSchedule(OfferDto o)
    {
        scheduleBox.Children.Clear();
        scheduleBox.Children.Add(new Label { Text = "Расписание турнира (сколько листков у значка колоды — столько карт можно выбрать)", TextColor = Colors.White, FontSize = 12 });
        const double w = 230, k = w / 660;
        var box = new AbsoluteLayout { WidthRequest = w, HeightRequest = 961 * k, HorizontalOptions = LayoutOptions.Start };
        var img = new Image { Source = ImageSource.FromFile(Arena.Asset("sched" + o.Sched)) };
        AbsoluteLayout.SetLayoutBounds((BindableObject)img, new Rect(0, 0, w, 961 * k));
        box.Children.Add(img);
        if (o.Round is >= 1 and <= 7)
        {
            var frame = new Border { Stroke = Colors.White, StrokeThickness = 3 };
            AbsoluteLayout.SetLayoutBounds((BindableObject)frame, new Rect(0, (4 + 136.5 * (o.Round - 1)) * k, 490 * k, 134 * k));
            box.Children.Add(frame);
        }
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => { bigImg.Source = ImageSource.FromFile(Arena.Asset("sched" + o.Sched)); bigText.Text = "Ваше расписание турнира"; overlay.IsVisible = true; };
        box.GestureRecognizers.Add(tap);
        scheduleBox.Children.Add(box);
    }

    void ShowBig(int id)
    {
        bigImg.Source = ImageSource.FromFile(Arena.Asset(id.ToString()));
        bigText.Text = arena.Describe(id);
        overlay.IsVisible = true;
    }

    async Task TakeCard(OfferDto o, int index)
    {
        var c = cards[o.Cards[index]];
        int[] remove = [];
        if (c.Fx == "pick_swap")
        {
            remove = Checked();
            if (remove.Length != c.N &&
                !await DisplayAlertAsync(c.Name, $"Чтобы взять дополнительную карту, отметьте в колоде карт: {c.N} (они будут убраны), затем нажмите на карту снова. Взять её без обмена?", "Взять без обмена", "Отмена"))
                return;
            if (remove.Length != c.N) remove = [];
        }
        await Send(MsgType.Pick, new PickDto(o.Level, index, remove));
    }

    int[] Checked() => deck.Children.Cast<HorizontalStackLayout>()
        .Select((row, i) => ((CheckBox)row.Children[0]).IsChecked ? i : -1).Where(i => i >= 0).ToArray();

    async Task Connect()
    {
        if (!System.Net.Mail.MailAddress.TryCreate(mail.Text?.Trim(), out _))
        {
            info.Text = "Введите свою почту, например name@mail.ru";
            return;
        }
        join.IsEnabled = false;
        try
        {
            if (link == null)
            {
                var tcp = new TcpClient();
                await tcp.ConnectAsync("127.0.0.1", 5555);
                link = new Connection(tcp);
                _ = Listen();
            }
            arena.Me = nick.Text?.Trim();
            await Send(MsgType.Join, new JoinDto(nick.Text?.Trim() ?? "", mail.Text?.Trim() ?? "", (int)count.Value));
        }
        catch (SocketException) { info.Text = "Сервер недоступен. Запустите сервер и нажмите «Играть»."; join.IsEnabled = true; }
    }

    async Task Send(MsgType t, object body)
    {
        try { await link.SendAsync(t, body); }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { info.Text = "Связь потеряна"; }
    }

    async Task Listen()
    {
        try { while (true) { var (t, j) = await link.ReceiveAsync(); Handle(t, j); } }
        catch (Exception e) { info.Text = "Связь потеряна: " + e.Message; }
    }

    static T Read<T>(byte[] j) => JsonSerializer.Deserialize<T>(j);

    void Handle(MsgType type, byte[] json)
    {
        switch (type)
        {
            case MsgType.Lobby:
                hud.Text = string.Join("\n", Read<PlayerDto[]>(json).Select(p => $"{(p.Ready ? "✔ " : "")}{p.Nick}:  ★ {p.Fans}   🏆 {p.Trophies}"));
                break;
            case MsgType.Choose: choosePending = Read<ChooseDto>(json); ShowChoose(); break;
            case MsgType.Offer: ShowOffer(Read<OfferDto>(json)); break;
            case MsgType.Match: { var m = Read<MatchDto>(json); matchMode = true; ApplyLayout(); turn.IsEnabled = false; arena.Enqueue(m, () => turn.IsEnabled = m.Active == nick.Text.Trim()); } break;
            case MsgType.Standings: Window.Title = $"{nick.Text} | {Read<TextDto>(json).Text}"; break;
            case MsgType.GameOver:
                champion = Read<TextDto>(json).Text;
                if (!arena.Busy) ShowChampion();
                break;
            case MsgType.Error: info.Text = Read<TextDto>(json).Text; join.IsEnabled = true; break;
        }
    }

    async void ShowChampion()
    {
        if (champion == null) return;
        var text = champion == nick.Text.Trim() ? "🏆 Вы победили в турнире!" : $"Турнир выиграл игрок {champion}";
        champion = null;
        info.Text = text;
        await DisplayAlertAsync("Конец игры", text, "OK");
    }

    void ShowOffer(OfferDto o)
    {
        matchMode = false;
        ApplyLayout();
        nick.IsEnabled = mail.IsEnabled = count.IsEnabled = false;
        info.Text = o.Level == null ? $"Раунд {o.Round}/7. Колоды: {string.Join(" или ", o.Levels.Select(l => $"{l} (выбрать {Rules.Picks(o.Round - 1, l)})"))}." : $"Раунд {o.Round}/7. Выберите карт: {o.Picks} (колода {o.Level})";
        BuildSchedule(o);
        offer.Children.Clear();
        swap.Clear();
        if (o.Level == null)
            foreach (var level in o.Levels)
            {
                var b = Btn($"Колода {level}: взять 5, выбрать {Rules.Picks(o.Round - 1, level)}");
                b.Clicked += async (_, _) => await Send(MsgType.Pick, new PickDto(level, -1, []));
                offer.Children.Add(b);
            }
        for (int i = 0; i < o.Cards.Length; i++)
        {
            int index = i;
            var image = new Image { Source = ImageSource.FromFile(Arena.Asset(o.Cards[i].ToString())), WidthRequest = 120 };
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) => await TakeCard(o, index);
            image.GestureRecognizers.Add(tap);
            var box = new CheckBox();
            swap.Add(box);
            var read = new Button { Text = "🔍 Читать", FontSize = 12, Padding = 2, HeightRequest = 32 };
            int id = o.Cards[i];
            read.Clicked += (_, _) => ShowBig(id);
            offer.Children.Add(new VerticalStackLayout { Children = { image, read, new HorizontalStackLayout { Children = { box, new Label { Text = "заменить", TextColor = Colors.White, VerticalOptions = LayoutOptions.Center } } } } });
        }
        deck.Children.Clear();
        foreach (var id in o.Deck)
        {
            var name = new Label { Text = $"{cards[id].Name} ({cards[id].Str}) {cards[id].Level}", TextColor = Colors.White, VerticalOptions = LayoutOptions.Center };
            var cardId = id;
            var read = new TapGestureRecognizer();
            read.Tapped += (_, _) => ShowBig(cardId);
            name.GestureRecognizers.Add(read);
            deck.Children.Add(new HorizontalStackLayout { Children = { new CheckBox(), name } });
        }
        reroll.IsEnabled = o.CanReroll && o.Picks > 0;
        ready.IsEnabled = o.Level != null && o.Picks == 0;
    }
}
