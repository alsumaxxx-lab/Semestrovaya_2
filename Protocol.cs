using System.Buffers.Binary;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace Challengers;

public enum MsgType : byte { Join = 1, Lobby, Offer, Pick, Reroll, Ready, Match, Standings, GameOver, Error, Disconnected, Reveal, Choose, Answer }
public record Card(int Id, string Name, string Set, string Level, int Str, int Copies, string Fx, string Arg, int N);
public record JoinDto(string Nick, string Email, int Players);
public record PlayerDto(string Nick, string Email, int Fans, int Trophies, bool Ready);
public record OfferDto(int Round, string[] Levels, int Picks, string Level, int[] Cards, int[] Deck, bool CanReroll, int Sched, int[] Parks);
public record PickDto(string Level, int Index, int[] Remove);
public record ReadyDto(int[] Remove);
public record Step(string Kind, int Side, int Card, int Atk, int Def, string Bench0, string Bench1, string Text, string Effect);
public record MatchDto(int Id, string P0, string P1, Step[] Steps, string Active, int Park);
public record ChooseDto(string Title, int[] Cards, int Min, int Max, bool Ordered);
public record AnswerDto(int[] Indices);
public record RerollDto(int[] Indices);
public record TextDto(string Text);

public sealed class Connection(TcpClient tcp)
{
    static readonly byte[] Key = Rfc2898DeriveBytes.Pbkdf2("challengers-local-key", Encoding.UTF8.GetBytes("ch-salt-2026"), 100_000, HashAlgorithmName.SHA256, 32);
    readonly NetworkStream s = tcp.GetStream();
    readonly SemaphoreSlim gate = new(1, 1);

    public async Task SendAsync(MsgType type, object body)
    {
        byte[] plain = [(byte)type, .. JsonSerializer.SerializeToUtf8Bytes(body)];
        var frame = new byte[4 + 28 + plain.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame, 28 + plain.Length);
        RandomNumberGenerator.Fill(frame.AsSpan(4, 12));
        using (var aes = new AesGcm(Key, 16))
            aes.Encrypt(frame.AsSpan(4, 12), plain, frame.AsSpan(32), frame.AsSpan(16, 16));
        await gate.WaitAsync();
        try { await s.WriteAsync(frame); }
        finally { gate.Release(); }
    }

    public async Task<(MsgType Type, byte[] Json)> ReceiveAsync()
    {
        var head = new byte[4];
        await s.ReadExactlyAsync(head);
        int len = BinaryPrimitives.ReadInt32BigEndian(head);
        if (len < 29 || len > 1_000_000) throw new InvalidDataException("Неверная длина кадра");
        var b = new byte[len];
        await s.ReadExactlyAsync(b);
        var plain = new byte[len - 28];
        using var aes = new AesGcm(Key, 16);
        aes.Decrypt(b.AsSpan(0, 12), b.AsSpan(28), b.AsSpan(12, 16), plain);
        return ((MsgType)plain[0], plain[1..]);
    }
    public void Close() => tcp.Close();
}

public static class Rules
{
    static readonly (string Level, int Picks)[][] Rounds =
        [[("A", 2)], [("A", 2)], [("A", 2), ("B", 1)], [("A", 2), ("B", 2)], [("B", 2)], [("B", 2), ("C", 1)], [("C", 2)]];
    public static int Picks(int round, string level) => Rounds[round].First(x => x.Level == level).Picks;

    public static readonly (int, string[])[] Schedule = [(2, ["A"]), (2, ["A"]), (2, ["A", "B"]), (2, ["A", "B"]), (2, ["B"]), (2, ["B", "C"]), (2, ["C"])];
}

public static class CardInfo
{
    public static string Describe(Card c) => c.Fx switch
    {
        "atk" => $"Атакуя: +{c.N} к силе",
        "per_trophy" => "Атакуя: +1 к силе за каждый трофей противника",
        "flag" => $"Обладая флагом: +{c.N} к силе",
        "flag_free" => "Обладая флагом: +1 к силе за каждое свободное место на скамье",
        "per_free" => "+1 к силе за каждое свободное место на скамье",
        "per" => $"+{c.N} к силе за каждую подходящую карту на скамье",
        "per_sets" => "+1 к силе за каждый уникальный символ набора на скамье",
        "if" => $"Если на скамье есть подходящая карта: +{c.N} к силе",
        "if_no" => $"Если на скамье нет таких карт: +{c.N} к силе",
        "if_deck" => $"Если в колоде не более 1 карты: +{c.N} к силе",
        "aura" => $"На скамье: ваши подходящие карты получают +{c.N} к силе",
        "aura_atk" => $"На скамье: ваши подходящие карты получают +{c.N} к силе во время атаки",
        "aura_flag" => $"На скамье: ваша карта с флагом получает +{c.N} к силе",
        "win_fans" => $"Захватив флаг: вы получаете фанатов: {c.N}",
        "win_bench" => "Захватив флаг: верхняя карта колоды противника уходит на его скамью",
        "lose_discard" => "Потеряв флаг: карта уходит в сброс",
        "lose_boost" => $"Потеряв флаг: следующая ваша карта получает +{c.N} к силе в атаке",
        "lose_best" => "Потеряв флаг: лучшая карта колоды кладётся наверх",
        "lose_top2" => "Потеряв флаг: из двух верхних карт лучшая остаётся наверху",
        "lose_swap" => "Потеряв флаг: карта убирается, вместо неё вы получаете карту уровня B",
        "clean" => $"Вернуть со скамьи в сброс карт: до {c.N}",
        "recall" => $"Вернуть карту со скамьи на верх колоды (до {c.N})",
        "mill" => "Противник сбрасывает верхнюю карту колоды",
        "mill_bottom" => "Нижняя карта вашей колоды уходит в сброс",
        "sort3" => "Три верхние карты колоды выкладываются от сильной к слабой",
        "top2" => "Из двух верхних карт лучшая остаётся наверху, другая уходит вниз",
        "bottom_weak" => "Самая слабая карта колоды уходит вниз",
        "gain_top" => "Верхняя карта колоды A ложится на верх вашей колоды",
        "gain_bottom" => "Две верхние карты колоды A уходят вниз вашей колоды",
        "give_opp" => "Противник кладёт верхнюю карту колоды B на верх своей колоды",
        "fans_deck" => $"Если в колоде не более 1 карты: фанатов +{c.N}",
        "fans_trophy" => $"Если у вас не более 3 трофеев: фанатов +{c.N}",
        "siren" => "Карта-усилитель со скамьи противника уходит в его сброс",
        _ => "Обычная карта без эффекта"
    };

}
