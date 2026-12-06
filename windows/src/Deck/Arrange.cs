namespace TFDeck.Deck;

/// <summary>칸 단위 사각형 하나를 차지하는 것. 배치 규칙이 다루는 단위다.</summary>
public interface IPlaced
{
    string Id { get; }
    int X { get; }
    int Y { get; }
    int W { get; }
    int H { get; }

    /// <summary>자리와 크기만 바꾼 것</summary>
    IPlaced At(int x, int y, int w, int h);
}

public static class Placed
{
    /// <summary>칸을 하나라도 같이 차지하면 겹친다.</summary>
    public static bool Overlaps(this IPlaced a, IPlaced b) =>
        a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H;

    public static bool Inside(this IPlaced a, int columns, int rows) =>
        a.X >= 0 && a.Y >= 0 && a.W >= 1 && a.H >= 1 && a.X + a.W <= columns && a.Y + a.H <= rows;

    internal static K Moved<K>(this K k, int x, int y) where K : IPlaced => (K)k.At(x, y, k.W, k.H);

    /// <summary>칸 수보다 크지 않게 줄인 것</summary>
    internal static K Shrunk<K>(this K k, int columns, int rows) where K : IPlaced =>
        (K)k.At(k.X, k.Y, Math.Min(k.W, columns), Math.Min(k.H, rows));

    /// <summary>읽는 순서: Y 가 작은 것 먼저, 같으면 X 가 작은 것 먼저</summary>
    public static int ReadingOrder(IPlaced a, IPlaced b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X);

    /// <summary>읽는 순서로 줄 세운 것. 같은 자리면 원래 순서를 지킨다.</summary>
    public static List<K> InReadingOrder<K>(this IEnumerable<K> keys) where K : IPlaced =>
        keys.OrderBy(k => k.Y).ThenBy(k => k.X).ToList();
}

/// <summary>
/// 배치 규칙 (protocol/README.md 의 '배치 규칙'). 덱(app)과 같은 결과를 내야 하므로
/// protocol/fixtures/arrange.json 으로 시험한다. 쪽마다 키는 읽는 순서로 둔다.
/// </summary>
public static class Arrange
{
    /// <summary>
    /// 놓기: key 를 쪽 page 에 둔다. 겹친 키만 가장 가까운 빈자리로 비키고, 자리가 없으면 다음 쪽으로 넘긴다.
    /// vacated 는 같은 쪽 안에서 옮길 때 그 키가 떠난 자리다. resize 면 왼쪽 위를 그대로 두고 크기만 자른다.
    /// 넘긴 키 수를 돌려준다.
    /// </summary>
    public static int Place<K>(List<List<K>> pages, int columns, int rows, int page, K key, K? vacated = default, bool resize = false)
        where K : IPlaced
    {
        int x = key.X, y = key.Y, w = key.W, h = key.H;
        if (resize)
        {
            w = Clamp(w, 1, columns - x);
            h = Clamp(h, 1, rows - y);
        }
        else
        {
            w = Clamp(w, 1, columns);
            h = Clamp(h, 1, rows);
            x = Clamp(x, 0, columns - w);
            y = Clamp(y, 0, rows - h);
        }
        var m = (K)key.At(x, y, w, h);
        var others = pages[page].Where(k => k.Id != m.Id).ToList();
        var fixedKeys = others.Where(k => !k.Overlaps(m)).Append(m).ToList();
        var over = new List<K>();
        foreach (var d in others.Where(k => k.Overlaps(m)).InReadingOrder())
        {
            // 읽는 순서로 보므로, 점수가 같으면 먼저 본 자리가 남는다
            (int Score, K Spot)? best = null;
            for (var sy = 0; sy <= rows - d.H; sy++)
            {
                for (var sx = 0; sx <= columns - d.W; sx++)
                {
                    var spot = d.Moved(sx, sy);
                    if (fixedKeys.Any(f => f.Overlaps(spot))) continue;
                    var distance = (sx - d.X) * (sx - d.X) + (sy - d.Y) * (sy - d.Y);
                    var score = distance * 2 + (vacated is not null && spot.Overlaps(vacated) ? 0 : 1);
                    if (best is null || score < best.Value.Score) best = (score, spot);
                }
            }
            if (best is { } found) fixedKeys.Add(found.Spot); else over.Add(d);
        }
        pages[page] = fixedKeys.InReadingOrder();
        foreach (var d in over) PutFrom(pages, columns, rows, page + 1, d);
        return over.Count;
    }

    /// <summary>쪽 page 부터 차례로 첫 빈자리에 넣는다. 끝까지 없으면 맨 뒤에 빈 쪽을 만들어 넣는다.</summary>
    public static void PutFrom<K>(List<List<K>> pages, int columns, int rows, int page, K key) where K : IPlaced
    {
        var k = key.Shrunk(columns, rows);
        for (var p = page; ; p++)
        {
            if (p == pages.Count) pages.Add([]);
            if (FirstFree(pages[p], columns, rows, k) is { } spot)
            {
                pages[p] = pages[p].Append(spot).InReadingOrder();
                return;
            }
        }
    }

    /// <summary>
    /// 다시 놓기: 칸 수나 방향이 바뀌었을 때. keep 은 방향이 그대로일 때 true 다.
    /// 넘긴 키 수를 돌려준다.
    /// </summary>
    public static int Refit<K>(List<List<K>> pages, int columns, int rows, bool keep) where K : IPlaced
    {
        var leftOver = new List<(int Page, K Key)>();
        var result = new List<List<K>>();
        for (var p = 0; p < pages.Count; p++)
        {
            var keys = pages[p];
            bool Stays(K k) => keep && k.Inside(columns, rows);
            var kept = keys.Where(Stays).ToList();
            var rest = keys.Where(k => !Stays(k)).Select(k => k.Shrunk(columns, rows)).ToList();

            (List<K> Placed, List<K> Left) Attempt(IEnumerable<K> order)
            {
                var placed = new List<K>(kept);
                var left = new List<K>();
                foreach (var k in order)
                {
                    if (FirstFree(placed, columns, rows, k) is { } spot) placed.Add(spot); else left.Add(k);
                }
                return (placed, left);
            }

            var best = Attempt(rest.InReadingOrder());
            if (best.Left.Count > 0)
            {
                // 큰 키부터 넣어 본다. 넓이가 같으면 원래 읽는 순서다.
                var big = Attempt(rest.OrderByDescending(k => k.W * k.H).ThenBy(k => k.Y).ThenBy(k => k.X));
                if (big.Left.Count < best.Left.Count) best = big;
            }
            result.Add(best.Placed.InReadingOrder());
            leftOver.AddRange(best.Left.Select(k => (p, k)));
        }
        pages.Clear();
        pages.AddRange(result);
        foreach (var (p, k) in leftOver) PutFrom(pages, columns, rows, p + 1, k);
        return leftOver.Count;
    }

    /// <summary>첫 빈자리에 놓은 key. 없으면 null.</summary>
    private static K? FirstFree<K>(List<K> keys, int columns, int rows, K key) where K : IPlaced
    {
        for (var y = 0; y <= rows - key.H; y++)
        {
            for (var x = 0; x <= columns - key.W; x++)
            {
                var spot = key.Moved(x, y);
                if (!keys.Any(k => k.Overlaps(spot))) return spot;
            }
        }
        return default;
    }

    private static int Clamp(int value, int low, int high) => Math.Max(low, Math.Min(high, value));
}
