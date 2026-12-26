namespace Challengers;

public class Arena : AbsoluteLayout
{
    const double Ratio = 4936.0 / 2044, CellX0 = 0.0194, CellPitch = 0.16205, CellW = 0.1517, Zoom = 1.7;
    readonly Queue<(MatchDto M, Step S, Action Done)> queue = new();
    readonly List<Image>[] table = [new(), new()];
    readonly List<(string Key, Image Img, Label Tag)>[] bench = [new(), new()];
    readonly Image bg;
    readonly Label flag = new() { Text = "🚩", FontSize = 40, IsVisible = false, ZIndex = 10 };
    readonly BoxView dim = new() { Color = Color.FromRgba(0, 0, 0, 150), IsVisible = false, ZIndex = 29 };
    readonly Image preview = new() { IsVisible = false, ZIndex = 30 };
    readonly Label previewText = new() { IsVisible = false, ZIndex = 31, FontSize = 18, TextColor = Colors.White, BackgroundColor = Color.FromRgba(0, 0, 0, 220), Padding = 10, HorizontalTextAlignment = TextAlignment.Center };
    readonly Label status = Plate(16), top = Plate(12), bottom = Plate(12);
    MatchDto match;
    Rect board;
    int holder = -1;
    public string Me;
    public Func<int, string> Describe = _ => "";
    TaskCompletionSource closed;
    public bool Busy { get; private set; }
    public event Action Idle;

    static Label Plate(int size) => new() { FontSize = size, TextColor = Colors.White, BackgroundColor = Color.FromRgba(0, 0, 0, 170), Padding = 6, ZIndex = 6, LineBreakMode = LineBreakMode.TailTruncation };

    public Arena()
    {
        IsClippedToBounds = true;
        bg = new Image { Source = ImageSource.FromFile(Asset("board0")), Aspect = Aspect.Fill };
        foreach (var v in new View[] { bg, flag, status, top, bottom, dim, preview, previewText }) Children.Add(v);
        status.Text = "Ожидание матча…";
        foreach (var v in new View[] { dim, preview, previewText })
        {
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => closed?.TrySetResult();
            v.GestureRecognizers.Add(tap);
        }
        SizeChanged += (_, _) => Place();
    }

    public static string Asset(string name) => Path.Combine(AppContext.BaseDirectory, "Assets", name + ".jpg");

    static void Bounds(View v, Rect r) => AbsoluteLayout.SetLayoutBounds((BindableObject)v, r);

    Rect R(double x, double y, double w, double h) =>
        new(board.X + x * board.Width, board.Y + y * board.Height, w * board.Width, h * board.Height);

    Rect BenchRect(int side, int i) => R(CellX0 + i * CellPitch, side == 0 ? 0.912 : 0.012, CellW, side == 0 ? 0.0865 : 0.086);

    Rect Slot(int side, int i)
    {
        double h = board.Height * 0.27, w = h * 2 / 3;
        double gap = Math.Min(w + 8, (board.Width * 0.84 - w) / Math.Max(1, table[side].Count - 1));
        return new(board.X + board.Width * 0.09 + i * gap, board.Y + board.Height * (side == 0 ? 0.545 : 0.17), w, h);
    }

    void Place()
    {
        if (Width <= 0 || Height <= 0) return;
        double bw = Width / Height > Ratio ? Height * Ratio : Width, bh = bw / Ratio;
        board = new((Width - bw) / 2, (Height - bh) / 2, bw, bh);
        Bounds(bg, board);
        for (int s = 0; s < 2; s++)
        {
            for (int i = 0; i < table[s].Count; i++) Bounds(table[s][i], Slot(s, i));
            for (int i = 0; i < bench[s].Count; i++)
            {
                var c = BenchRect(s, i);
                double vh = c.Height * Zoom, vw = vh * 1.5;
                double cy = s == 0 ? c.Bottom - vh / 2 : c.Top + vh / 2;
                Bounds(bench[s][i].Img, new Rect(c.Center.X - vh / 2, cy - vw / 2, vh, vw));
                Bounds(bench[s][i].Tag, new Rect(c.Right - 34, s == 0 ? c.Bottom - 24 : c.Top, 34, 24));
            }
        }
        Bounds(top, R(0.74, 0.405, 0.25, 0.04));
        Bounds(bottom, R(0.74, 0.54, 0.25, 0.04));
        Bounds(status, R(0.09, 0.45, 0.82, 0.08));
        Bounds(dim, board);
        double ph = board.Height * 0.66, pw = ph * 2 / 3;
        Bounds(preview, new Rect(board.Center.X - pw / 2, board.Y + board.Height * 0.04, pw, ph));
        Bounds(previewText, new Rect(board.X + board.Width * 0.2, board.Y + board.Height * 0.72, board.Width * 0.6, board.Height * 0.26));
    }

    void SetBench(int side, string text)
    {
        var slots = (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);
        var list = bench[side];
        for (int i = 0; i < slots.Length; i++)
        {
            if (i < list.Count && list[i].Key == slots[i]) continue;
            if (i < list.Count) { Children.Remove(list[i].Img); Children.Remove(list[i].Tag); }
            var ids = slots[i].Split(',').Select(int.Parse).ToArray();
            var img = new Image { Source = ImageSource.FromFile(Asset(ids[0].ToString())), Rotation = 90, ZIndex = 3 };
            Readable(img, ids[0]);
            var tag = new Label { Text = "×" + ids.Length, IsVisible = ids.Length > 1, TextColor = Colors.White, BackgroundColor = Colors.DarkRed, HorizontalTextAlignment = TextAlignment.Center, ZIndex = 4 };
            Children.Add(img);
            Children.Add(tag);
            if (i < list.Count) list[i] = (slots[i], img, tag); else list.Add((slots[i], img, tag));
        }
        while (list.Count > slots.Length)
        {
            Children.Remove(list[^1].Img);
            Children.Remove(list[^1].Tag);
            list.RemoveAt(list.Count - 1);
        }
        Place();
    }

    async Task ToBench(int side)
    {
        var old = table[side].ToList();
        if (old.Count == 0) return;
        double dy = BenchRect(side, 0).Center.Y - Slot(side, 0).Center.Y;
        await Task.WhenAll(old.Select(i => Task.WhenAll(i.TranslateToAsync(0, dy, 450, Easing.CubicIn), i.FadeToAsync(0.2, 450))));
        ClearSide(side);
    }

    void ClearSide(int side)
    {
        foreach (var i in table[side]) Children.Remove(i);
        table[side].Clear();
    }

    void Readable(Image image, int card)
    {
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => { if (closed == null) await ShowCard(card, Describe(card)); };
        image.GestureRecognizers.Add(tap);
    }

    void Put(int side, int card)
    {
        var image = new Image { Source = ImageSource.FromFile(Asset(card.ToString())), ZIndex = 2 };
        Readable(image, card);
        table[side].Add(image);
        Children.Add(image);
    }

    public async void Enqueue(MatchDto m, Action done)
    {
        foreach (var s in m.Steps) queue.Enqueue((m, s, null));
        queue.Enqueue((m, null, done));
        if (Busy) return;
        Busy = true;
        try { while (queue.Count > 0) { var (dto, step, cb) = queue.Dequeue(); await Show(dto, step); cb?.Invoke(); } }
        finally { Busy = false; }
        Idle?.Invoke();
    }

    async Task Show(MatchDto m, Step s)
    {
        bool fresh = match == null || m.Id != match.Id;
        match = m;
        if (fresh) { ClearSide(0); ClearSide(1); holder = -1; flag.IsVisible = false; SetBench(0, null); SetBench(1, null); bg.Source = ImageSource.FromFile(Asset("board" + m.Park)); }
        bottom.Text = m.P0;
        top.Text = m.P1;
        if (s != null && s.Kind != "capture") { SetBench(0, s?.Bench0); SetBench(1, s?.Bench1); }
        if (s == null) { if (m.Active != null) status.Text = $"Ход игрока {m.Active}"; return; }
        status.Text = $"{s.Text}   Атака {s.Atk} / Защита {s.Def}";
        bool mine = (s.Side == 0 ? m.P0 : m.P1) == Me;
        if (mine && (s.Kind == "play" || s.Kind == "capture" && table[s.Side].Count == 0 && s.Card >= 0)) await ShowCard(s.Card, s.Effect);
        if (s.Kind == "play")
        {
            if (holder == s.Side) { ClearSide(s.Side); holder = -1; }
            Put(s.Side, s.Card);
            var card = table[s.Side][^1];
            card.TranslationX = Width;
            Place();
            await card.TranslateToAsync(0, 0, 400, Easing.CubicOut);
        }
        else if (s.Kind == "capture")
        {
            await ToBench(1 - s.Side);
            SetBench(0, s.Bench0);
            SetBench(1, s.Bench1);
            if (table[s.Side].Count == 0) Put(s.Side, s.Card);
            holder = s.Side;
            flag.IsVisible = true;
            Place();
            var r = Slot(s.Side, table[s.Side].Count - 1);
            await flag.TranslateToAsync(r.Right - 30, r.Top, 450, Easing.SpringOut);
        }
        else if (s.Kind == "win")
        {
            if (mine) await Fireworks();
            else await Task.Delay(1200);
        }
        await Task.Delay(200);
    }

    static async Task Spark(BoxView p, int delay, double dx, double dy)
    {
        await Task.Delay(delay);
        p.Opacity = 1;
        await Task.WhenAll(p.TranslateToAsync(dx, dy, 1100, Easing.CubicOut), p.FadeToAsync(0, 1100));
    }

    async Task ShowCard(int card, string effect)
    {
        closed = new TaskCompletionSource();
        preview.Source = ImageSource.FromFile(Asset(card.ToString()));
        previewText.Text = effect + "\n\n(нажмите, чтобы продолжить)";
        (dim.IsVisible, preview.IsVisible, previewText.IsVisible) = (true, true, true);
        (dim.Opacity, preview.Opacity, previewText.Opacity) = (0, 0, 0);
        Place();
        await Task.WhenAll(dim.FadeToAsync(1, 200), preview.FadeToAsync(1, 200), previewText.FadeToAsync(1, 200));
        await closed.Task;
        await Task.WhenAll(dim.FadeToAsync(0, 150), preview.FadeToAsync(0, 150), previewText.FadeToAsync(0, 150));
        (dim.IsVisible, preview.IsVisible, previewText.IsVisible) = (false, false, false);
        closed = null;
    }

    async Task Fireworks()
    {
        Color[] colors = [Colors.Gold, Colors.Red, Colors.DeepSkyBlue, Colors.Lime, Colors.Magenta];
        var parts = new List<BoxView>();
        var tasks = new List<Task>();
        for (int b = 0; b < 5; b++)
        {
            double cx = Width * (0.15 + 0.7 * Random.Shared.NextDouble()), cy = Height * (0.15 + 0.4 * Random.Shared.NextDouble());
            uint delay = (uint)(b * 350);
            for (int i = 0; i < 26; i++)
            {
                double ang = i * Math.PI * 2 / 26, dist = 90 + Random.Shared.Next(70);
                var p = new BoxView { Color = colors[(b + i) % 5], CornerRadius = 4, Opacity = 0, ZIndex = 20 };
                Bounds(p, new Rect(cx, cy, 8, 8));
                Children.Add(p);
                parts.Add(p);
                tasks.Add(Spark(p, (int)delay, Math.Cos(ang) * dist, Math.Sin(ang) * dist + 40));
            }
        }
        await Task.WhenAll(tasks);
        foreach (var p in parts) Children.Remove(p);
    }
}
