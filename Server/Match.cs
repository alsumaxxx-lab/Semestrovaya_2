namespace Challengers;

public class Side
{
    public List<Card> Deck, Pile = new(), Discard = new();
    public Dictionary<string, List<Card>> Bench = new();
    public int Fans, Trophies, Boost;
    public List<Card> Gained = new(), Removed = new();
    public Func<string, Card> Pool;
    public string BenchText => string.Join(";", Bench.Values.Select(v => string.Join(",", v.Select(c => c.Id))));
}

public record Pending(int Side, string Title, int[] Cards, int Min, int Max, bool Ordered, bool Mid, Action<int[]> Apply, Func<int[]> Auto);

public static class Match
{
    public static bool Is(Card c, string a) => a switch
    {
        "*" => true, "s1" => c.Str == 1, "s2" => c.Str == 2, "s3" => c.Str == 3, "le3" => c.Str <= 3,
        "lvlB" => c.Level == "B", "novice" => c.Name == "Новичок", _ => c.Set == a
    };

    static int Power(Card c, Side me, Side opp, bool attacking, bool holding)
    {
        var bench = me.Bench.Values.SelectMany(x => x).ToList();
        int free = 6 - me.Bench.Count;
        int p = c.Str + c.Fx switch
        {
            "atk" when attacking => c.N,
            "per_trophy" when attacking => opp.Trophies,
            "flag" when holding => c.N,
            "flag_free" when holding => free,
            "per_free" => free,
            "per" => c.N * bench.Count(b => Is(b, c.Arg)),
            "per_sets" => bench.Select(b => b.Set).Distinct().Count(),
            "if" when bench.Any(b => Is(b, c.Arg)) => c.N,
            "if_no" when !bench.Any(b => Is(b, c.Arg)) => c.N,
            "if_deck" when me.Deck.Count <= 1 => c.N,
            _ => 0
        };
        return p + bench.Where(b => (b.Fx == "aura" || b.Fx == "aura_atk" && attacking || b.Fx == "aura_flag" && holding) && Is(c, b.Arg)).Sum(b => b.N);
    }

    static bool ToBench(Side s, Card c)
    {
        if (!s.Bench.TryGetValue(c.Name, out var slot))
        {
            if (s.Bench.Count == 6) return false;
            s.Bench[c.Name] = slot = new();
        }
        slot.Add(c);
        return true;
    }

    static Card Draw(Side s) { var c = s.Deck[0]; s.Deck.RemoveAt(0); return c; }
    static List<Card> BenchCards(Side s, Func<Card, bool> f) => s.Bench.Values.SelectMany(x => x).Where(f).ToList();
    static void FromBench(Side s, Card c)
    {
        var slot = s.Bench[c.Name];
        slot.Remove(c);
        if (slot.Count == 0) s.Bench.Remove(c.Name);
    }
    static int[] Weakest(List<Card> l, int n) => Enumerable.Range(0, l.Count).OrderBy(i => l[i].Str).Take(n).ToArray();
    static int[] Strongest(List<Card> l, int n) => Enumerable.Range(0, l.Count).OrderByDescending(i => l[i].Str).Take(n).ToArray();

    static void Gain(Side s, string level, bool top)
    {
        var c = s.Pool(level);
        if (c == null) return;
        s.Gained.Add(c);
        s.Deck.Insert(top ? 0 : s.Deck.Count, c);
    }

    static Pending Ask(int side, string title, List<Card> cards, int min, int max, bool ordered, bool mid, Action<int[]> apply, Func<int[]> auto) =>
        new(side, title, cards.Select(c => c.Id).ToArray(), min, max, ordered, mid, apply, auto);

    static Pending OnReveal(Card c, Side[] S, int a, bool mid)
    {
        Side me = S[a], opp = S[1 - a];
        switch (c.Fx)
        {
            case "mill" when opp.Deck.Count > 0: opp.Discard.Add(Draw(opp)); break;
            case "mill_bottom" when me.Deck.Count > 0: me.Discard.Add(me.Deck[^1]); me.Deck.RemoveAt(me.Deck.Count - 1); break;
            case "gain_top": Gain(me, "A", true); break;
            case "gain_bottom": Gain(me, "A", false); Gain(me, "A", false); break;
            case "give_opp": Gain(opp, "B", true); break;
            case "fans_deck" when me.Deck.Count <= 1: me.Fans += c.N; break;
            case "fans_trophy" when me.Trophies <= 3: me.Fans += c.N; break;
            case "clean":
            {
                var cand = BenchCards(me, x => c.Arg == "." || Is(x, c.Arg));
                if (cand.Count == 0) break;
                int max = Math.Min(c.N, cand.Count);
                return Ask(a, $"{c.Name}: какие карты убрать со скамьи в сброс?", cand, 0, max, false, mid,
                    ix => { foreach (var i in ix) { FromBench(me, cand[i]); me.Discard.Add(cand[i]); } }, () => Weakest(cand, max));
            }
            case "recall":
            {
                var cand = BenchCards(me, x => Is(x, c.Arg));
                if (cand.Count == 0) break;
                int max = Math.Min(c.N, cand.Count), min = c.Arg == "novice" ? 0 : max;
                return Ask(a, $"{c.Name}: какие карты со скамьи вернуть на верх колоды?", cand, min, max, false, mid,
                    ix => { foreach (var i in ix) { FromBench(me, cand[i]); me.Deck.Insert(0, cand[i]); } }, () => Strongest(cand, max));
            }
            case "siren":
            {
                var cand = BenchCards(opp, _ => true);
                if (cand.Count == 0) break;
                return Ask(a, $"{c.Name}: убрать карту со скамьи противника в его сброс? (можно никого)", cand, 0, 1, false, mid,
                    ix => { foreach (var i in ix) { FromBench(opp, cand[i]); opp.Discard.Add(cand[i]); } },
                    () => Enumerable.Range(0, cand.Count).Where(i => cand[i].Fx.StartsWith("aura")).Take(1).ToArray());
            }
            case "sort3":
            {
                var top = me.Deck.Take(3).ToList();
                if (top.Count < 2) break;
                return Ask(a, $"{c.Name}: расположите 3 верхние карты колоды (первая выбранная ляжет сверху)", top, top.Count, top.Count, true, mid,
                    ix => { me.Deck.RemoveRange(0, top.Count); me.Deck.InsertRange(0, ix.Select(i => top[i])); }, () => Strongest(top, top.Count));
            }
            case "top2": return TopTwo(c, me, a, mid);
            case "bottom_weak" when me.Deck.Count > 1:
            {
                var all = me.Deck.ToList();
                return Ask(a, $"{c.Name}: просмотрите колоду и выберите карту, которая уйдёт вниз", all, 1, 1, false, mid,
                    ix => { var card = all[ix[0]]; me.Deck.RemoveAt(ix[0]); me.Deck.Add(card); }, () => Weakest(all, 1));
            }
        }
        return null;
    }

    static Pending TopTwo(Card c, Side me, int a, bool mid)
    {
        var top = me.Deck.Take(2).ToList();
        if (top.Count < 2) return null;
        return Ask(a, $"{c.Name}: какая из двух верхних карт останется наверху? (другая уйдёт вниз колоды)", top, 1, 1, false, mid,
            ix => { me.Deck.RemoveRange(0, 2); me.Deck.Insert(0, top[ix[0]]); me.Deck.Add(top[1 - ix[0]]); }, () => Strongest(top, 1));
    }

    static Pending OnLose(Card l, Side loser, int side)
    {
        if (l.Fx == "lose_top2") return TopTwo(l, loser, side, false);
        if (l.Fx != "lose_best" || loser.Deck.Count == 0) return null;
        var all = loser.Deck.ToList();
        return Ask(side, $"{l.Name} потеряла флаг: выберите карту колоды, которая ляжет наверх", all, 1, 1, false, false,
            ix => { var card = all[ix[0]]; loser.Deck.RemoveAt(ix[0]); loser.Deck.Insert(0, card); }, () => Strongest(all, 1));
    }

    public class Duel
    {
        public readonly Side[] S;
        public readonly string[] Names;
        public int Active, Winner = -1;
        public Pending Pending;
        Card holder;
        int holderSide, atk, def, boost;
        List<Card> line = new();
        readonly List<Step> log = new();

        public Duel(Side[] s, string[] names, int first) { (S, Names, Active) = (s, names, first); }

        void Add(string kind, int side, Card c, string text) =>
            log.Add(new(kind, side, c?.Id ?? -1, atk, def, S[0].BenchText, S[1].BenchText, text, c == null ? "" : CardInfo.Describe(c)));
        Step[] End(int w, string why) { Winner = w; Add("win", w, null, $"Победил {Names[w]}! {why}"); return log.ToArray(); }

        public Step[] Reveal()
        {
            log.Clear();
            if (Winner >= 0 || Pending != null) return [];
            int a = Active;
            Side me = S[a], opp = S[1 - a];
            if (me.Deck.Count == 0) return End(1 - a, $"У игрока {Names[a]} кончились карты.");
            var c = Draw(me);
            if (holder == null)
            {
                (holder, holderSide) = (c, a);
                me.Pile.Add(c);
                if (c.Fx == "win_fans") me.Fans += c.N;
                Pending = OnReveal(c, S, a, false);
                def = Power(c, me, opp, false, true);
                Add("capture", a, c, $"{Names[a]} начинает: {c.Name}");
                Active = 1 - a;
                return log.ToArray();
            }
            line.Add(c);
            boost += me.Boost;
            me.Boost = 0;
            Pending = OnReveal(c, S, a, true);
            if (Pending != null)
            {
                atk = line.Sum(x => Power(x, me, opp, true, false)) + boost;
                def = Power(holder, opp, me, false, true);
                Add("play", a, c, $"{Names[a]} открывает: {c.Name}");
            }
            else Finish(false);
            return log.ToArray();
        }

        public Step[] Resolve(int[] answer)
        {
            log.Clear();
            var p = Pending;
            if (p == null) return [];
            Pending = null;
            var ix = answer?.Distinct().Where(i => i >= 0 && i < p.Cards.Length).ToArray();
            if (ix == null || ix.Length < p.Min || ix.Length > p.Max) ix = p.Auto();
            p.Apply(ix);
            if (p.Mid) Finish(true);
            else
            {
                def = Power(holder, S[holderSide], S[1 - holderSide], false, true);
                Add("update", holderSide, null, "Эффект применён");
            }
            return log.ToArray();
        }

        void Finish(bool announced)
        {
            int a = Active;
            Side me = S[a], opp = S[1 - a];
            var c = line[^1];
            atk = line.Sum(x => Power(x, me, opp, true, false)) + boost;
            def = Power(holder, opp, me, false, true);
            if (announced) Add("update", a, null, "Эффект применён");
            else Add("play", a, c, $"{Names[a]} открывает: {c.Name}");
            if (atk < def) return;

            var lost = opp.Pile.ToList();
            opp.Pile.Clear();
            me.Pile.AddRange(line);
            (holder, holderSide) = (line[^1], a);
            for (int k = 0; k < lost.Count; k++)
            {
                var l = lost[k];
                if (k == lost.Count - 1)
                {
                    if (l.Fx == "lose_boost") opp.Boost = l.N;
                    if (l.Fx == "lose_discard") { opp.Discard.Add(l); continue; }
                    if (l.Fx == "lose_swap")
                    {
                        opp.Removed.Add(l);
                        var b = opp.Pool("B");
                        if (b != null) { opp.Gained.Add(b); opp.Discard.Add(b); }
                        continue;
                    }
                }
                if (!ToBench(opp, l)) { End(a, $"Скамья игрока {Names[1 - a]} переполнена."); return; }
            }
            if (holder.Fx == "win_fans") me.Fans += holder.N;
            if (holder.Fx == "win_bench" && opp.Deck.Count > 0 && !ToBench(opp, Draw(opp)))
            { End(a, $"Скамья игрока {Names[1 - a]} переполнена."); return; }
            def = Power(holder, me, opp, false, true);
            Add("capture", a, holder, $"{Names[a]} захватывает флаг!");
            line = new();
            boost = 0;
            Active = 1 - a;
            Pending = OnLose(lost[^1], opp, 1 - a);
        }
    }
}
