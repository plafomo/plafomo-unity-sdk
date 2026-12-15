using System;

namespace Plafomo.Tests
{
    public static class JsonTests
    {
        public static void Run()
        {
            Console.WriteLine("[Json]");

            TestRunner.Test("json: parses the frozen success shape", () =>
            {
                string body = "{\"results\":[{\"p\":\"trophy_1\",\"s\":\"provisional\"},{\"p\":\"trophy_2\",\"s\":\"held\",\"r\":\"daily_cap\"},{\"p\":\"x\",\"s\":\"duplicate\"},{\"p\":\"y\",\"s\":\"rejected\",\"r\":\"unknown_achievement\"}]}";
                JsonValue j = Json.Parse(body);
                Assert.Equal(JsonKind.Object, j.Kind, "root kind");
                JsonValue results = j["results"];
                Assert.NotNull(results, "results present");
                Assert.Equal(JsonKind.Array, results.Kind, "results kind");
                Assert.Equal(4, results.Count, "results count");
                Assert.Equal("trophy_1", results[0]["p"].AsString(), "p0");
                Assert.Equal("provisional", results[0]["s"].AsString(), "s0");
                Assert.Null(results[0]["r"], "r0 absent -> null");
                Assert.Equal("daily_cap", results[1]["r"].AsString(), "r1");
                Assert.Equal("unknown_achievement", results[3]["r"].AsString(), "r3");
            });

            TestRunner.Test("json: parses error shapes incl. server_minute", () =>
            {
                JsonValue e1 = Json.Parse("{\"error\":\"bad_auth\"}");
                Assert.Equal("bad_auth", e1["error"].AsString(), "error code");
                JsonValue e2 = Json.Parse("{\"error\":\"clock_skew\",\"server_minute\":29955637}");
                Assert.Equal("clock_skew", e2["error"].AsString(), "error code");
                Assert.Equal(29955637L, e2["server_minute"].AsLong().Value, "server_minute");
            });

            TestRunner.Test("json: numbers (int, negative, float)", () =>
            {
                JsonValue j = Json.Parse("{\"a\":42,\"b\":-7,\"c\":3.5,\"d\":0}");
                Assert.Equal(42L, j["a"].AsLong().Value, "int");
                Assert.Equal(-7L, j["b"].AsLong().Value, "negative");
                Assert.Equal(3.5, j["c"].AsDouble(), "float");
                Assert.Equal(0L, j["d"].AsLong().Value, "zero");
            });

            TestRunner.Test("json: string escapes round-trip", () =>
            {
                string tricky = "quote:\" backslash:\\ newline:\n tab:\t unicode:\u00e9 control:\u0001";
                string encoded = "{\"v\":\"" + Json.Escape(tricky) + "\"}";
                JsonValue j = Json.Parse(encoded);
                Assert.Equal(tricky, j["v"].AsString(), "round-trip");
            });

            TestRunner.Test("json: nested objects and arrays", () =>
            {
                JsonValue j = Json.Parse("{\"a\":{\"b\":[1,2,{\"c\":\"d\"}]},\"e\":null,\"f\":true}");
                Assert.Equal("d", j["a"]["b"][2]["c"].AsString(), "deep access");
                Assert.Equal(JsonKind.Null, j["e"].Kind, "null kind");
                Assert.True(j["f"].BoolValue, "true");
            });

            TestRunner.Test("json: malformed input throws JsonParseException", () =>
            {
                string[] bad = { "{", "{\"a\"}", "{\"a\":}", "[1,]", "tru", "", "  ", "{\"a\":1,}", "xyz" };
                foreach (string s in bad)
                    Assert.Throws<JsonParseException>(() => Json.Parse(s), "must throw for: [" + s + "]");
            });

            TestRunner.Test("json: Escape handles control chars", () =>
            {
                Assert.Equal("\\n\\r\\t\\\"\\\\", Json.Escape("\n\r\t\"\\"), "escape specials");
                Assert.Equal("\\u0001", Json.Escape("\u0001"), "control char");
                Assert.Equal("", Json.Escape(null), "null -> empty");
            });
        }
    }
}
