using System.Text.Json.Nodes;
using TFDeck.Deck;
using Xunit;

namespace TFDeck.Tests;

/// <summary>protocol/fixtures/arrange.json. 덱(app)도 같은 파일로 시험한다.</summary>
public class ArrangeTests
{
    private static JsonArray FixtureCases() => Fixture.Object("arrange.json")["cases"]!.AsArray();

    private static Placement ToPlacement(JsonNode? node)
    {
        var o = node!.AsObject();
        return new Placement((string)o["id"]!, (int?)o["x"] ?? 0, (int?)o["y"] ?? 0, (int)o["w"]!, (int)o["h"]!);
    }

    private static List<List<Placement>> Pages(JsonNode? node) =>
        node!.AsArray().Select(page => page!.AsArray().Select(ToPlacement).ToList()).ToList();

    private static string Show(List<List<Placement>> pages) =>
        string.Join(" | ", pages.Select(page => string.Join(" ", page.Select(k => $"{k.Id}@{k.X},{k.Y} {k.W}x{k.H}"))));

    public static TheoryData<int> Indices
    {
        get
        {
            var data = new TheoryData<int>();
            for (var i = 0; i < FixtureCases().Count; i++) data.Add(i);
            return data;
        }
    }

    [Theory(DisplayName = "배치 규칙의 예제와 같은 결과를 낸다")]
    [MemberData(nameof(Indices))]
    public void ArrangeMatchesFixture(int index)
    {
        var c = FixtureCases()[index]!.AsObject();
        var name = (string)c["name"]!;
        var columns = (int)c["columns"]!;
        var rows = (int)c["rows"]!;
        var result = Pages(c["pages"]);
        var (op, a) = c["op"]!.AsObject().First();
        var args = a!.AsObject();

        (int Page, Placement Key) Find(string id)
        {
            var p = result.FindIndex(page => page.Any(k => k.Id == id));
            return (p, result[p].First(k => k.Id == id));
        }
        void Remove(string id, int page) => result[page].RemoveAll(k => k.Id == id);

        var overflow = 0;
        switch (op)
        {
            case "move":
            {
                var (from, key) = Find((string)args["id"]!);
                var to = (int)args["page"]!;
                var moved = key with { X = (int)args["x"]!, Y = (int)args["y"]! };
                if (from == to)
                {
                    overflow = Arrange.Place(result, columns, rows, to, moved, vacated: key);
                }
                else
                {
                    Remove(key.Id, from);
                    overflow = Arrange.Place(result, columns, rows, to, moved);
                }
                break;
            }
            case "resize":
            {
                var (page, key) = Find((string)args["id"]!);
                var bigger = key with { W = (int)args["w"]!, H = (int)args["h"]! };
                overflow = Arrange.Place(result, columns, rows, page, bigger, resize: true);
                break;
            }
            case "add":
                overflow = Arrange.Place(result, columns, rows, (int)args["page"]!, ToPlacement(args["key"]));
                break;
            case "add_first":
                Arrange.PutFrom(result, columns, rows, (int)args["page"]!, ToPlacement(args["key"]));
                break;
            case "send":
            {
                var (from, key) = Find((string)args["id"]!);
                Remove(key.Id, from);
                Arrange.PutFrom(result, columns, rows, (int)args["page"]!, key);
                break;
            }
            case "refit":
                (columns, rows) = ((int)args["columns"]!, (int)args["rows"]!);
                overflow = Arrange.Refit(result, columns, rows, (bool)args["keep"]!);
                break;
            default:
                Assert.Fail($"모르는 경우: {op}");
                break;
        }

        var expect = c["expect"]!.AsObject();
        var expected = Pages(expect["pages"]);
        Assert.True(columns == (int)expect["columns"]! && rows == (int)expect["rows"]!, name);
        Assert.True(result.Count == expected.Count && result.Zip(expected).All(p => p.First.SequenceEqual(p.Second)),
            $"{name}\nexpected: {Show(expected)}\nactual:   {Show(result)}");
        Assert.True(overflow == (int)expect["overflow"]!, name);
    }

    [Fact(DisplayName = "예제는 21경우다")]
    public void AllCases()
    {
        Assert.Equal(21, FixtureCases().Count);
    }
}
