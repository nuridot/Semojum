using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Semojum.Core;
using Semojum.Core.Integration;
using Semojum.Feature.Settings;

internal static class VisualOptionsContractChecks
{
    public static IEnumerable<(string Name, Func<Task> Run)> Tests()
    {
        yield return ("Visual catalog respects displayOrder and stable unranked order without renumbering choices", Catalog);
        yield return ("Account and form APIs preserve numbered visual options and whole-map clearing", Settings);
        yield return ("Upload, effective job options, save and SMJ retain numbered visual policy", Jobs);
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            request.RequestUri!.AbsolutePath == "/api/auth/login"
                ? Task.FromResult(Ok(new { accessToken = "fixture", refreshToken = "fixture", role = "ROLE_USER" }))
                : send(request);
    }
    private static HttpResponseMessage Ok(object result) => new(HttpStatusCode.OK)
    { Content = new StringContent(JsonSerializer.Serialize(new { isSuccess = true, code = "COMMON2000", result }), Encoding.UTF8, "application/json") };
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private static JsonObject Options() => JsonNode.Parse("""
        {"visualDescriptions":{"figure":{"options":["상세"],"defaultOption":"상세"}},
         "visualOptions":{"image":{"options":[2,11,12],"defaultOption":12},
                          "table":{"options":[2,5]},"diagram":{"options":[],"defaultOption":0}}}
        """)!.AsObject();
    private static void CheckPolicy(BrailleOptions value)
    {
        var policy = value.VisualOptions!;
        Check(policy["image"].Options.SequenceEqual([2, 11, 12]) && policy["image"].DefaultOption == 12, "Image IDs and explicit default round trip");
        Check(policy["table"].DefaultOption == 0 && policy["table"].Options.SequenceEqual([2, 5]), "Missing default means AI default");
        Check(policy["diagram"].Options.Length == 0, "Empty options retain unrestricted category");
    }
    private static void CheckWire(JsonNode body)
    {
        Check(body["visualDescriptions"] is null, "Numbered writes must omit the legacy map");
        var policy = body["visualOptions"]!.AsObject();
        Check(policy.Count == 3 && policy["image"]!["defaultOption"]!.GetValue<int>() == 12, "Wire values use canonical keys and numbered defaults");
        Check(policy["image"]!["options"]!.ToJsonString() == "[2,11,12]", "Wire options retain stable IDs");
        Check(policy["table"]!["defaultOption"]!.GetValue<int>() == 0 && policy["diagram"]!["options"]!.AsArray().Count == 0, "AI default and unrestricted category reach the server");
    }

    private static async Task Catalog()
    {
        var response = JsonNode.Parse("""
            [{"elementType":"image","option":1,"label":"생략","displayOrder":0},
             {"elementType":"image","option":12,"label":"자세히","displayOrder":2},
             {"elementType":"table","option":5,"label":"번호 체계","displayOrder":1},
             {"elementType":"image","option":2,"label":"기본","displayOrder":1},
             {"elementType":"image","option":11,"label":"단순","displayOrder":2},
             {"elementType":"image","option":7,"label":"줄글"},
             {"elementType":"image","option":6,"label":"별책 참조","displayOrder":0}]
            """)!;
        using var http = new HttpClient(new Handler(request =>
        {
            Check(request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath == "/api/users/visual-options", "Catalog endpoint");
            Check(request.Headers.Authorization?.Scheme == "Bearer", "Catalog requires authentication");
            return Task.FromResult(Ok(response));
        }));
        var api = new SemojumApiClient(http); await api.LoginAsync("fixture", "fixture");
        var client = new SettingsClient(api);
        var catalog = (await client.VisualOptionsAsync(default))!;
        Check(catalog.Choices["figure"].Select(c => c.Option).SequenceEqual([2, 12, 11, 1, 7, 6]), "Positive ranks sort first, ties and unranked rows keep received order");
        Check(catalog.Choices["figure"][0].Label == "기본" && catalog.Choices["table"][0].Option == 5, "Catalog labels and independent category IDs survive sorting");
        foreach (var row in response.AsArray()) row!.AsObject().Remove("displayOrder");
        catalog = (await client.VisualOptionsAsync(default))!;
        Check(catalog.Choices["figure"].Select(c => c.Option).SequenceEqual([1, 12, 2, 11, 7, 6]), "Older catalogs without ranks retain their original order");
    }

    private static async Task Settings()
    {
        var defaults = Options();
        var form = new JsonObject { ["formId"] = "form-1", ["name"] = "번호 양식", ["builtin"] = false,
            ["baseFormId"] = "builtin:BOOK", ["layoutOptions"] = new JsonObject(), ["brailleOptions"] = Options() };
        var calls = new List<string>();
        using var http = new HttpClient(new Handler(async request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            calls.Add(request.Method + " " + path);
            if (path == "/api/users/braille-options")
            {
                if (request.Method == HttpMethod.Put) defaults = JsonNode.Parse(await request.Content!.ReadAsStringAsync())!.AsObject();
                return Ok(defaults);
            }
            if (request.Method == HttpMethod.Get) return Ok(new { items = new[] { form } });
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync())!;
            form["brailleOptions"] = body["brailleOptions"]!.DeepClone();
            return Ok(form);
        }));
        var api = new SemojumApiClient(http); await api.LoginAsync("fixture", "fixture");
        var client = new SettingsClient(api);
        var initial = await client.DefaultsAsync(); CheckPolicy(initial.Options);
        CheckPolicy((await client.SaveDefaultsAsync(initial)).Options); CheckWire(defaults);
        var listed = (await client.FormsAsync()).Single(); CheckPolicy(listed.Options);
        CheckPolicy((await client.SaveFormAsync(null, listed.Name, listed.BaseFormId, listed.Layout, listed.Options)).Options);
        CheckWire(form["brailleOptions"]!);
        var cleared = initial.Options with { VisualOptions = [] };
        Check((await client.SaveDefaultsAsync(initial with { Options = cleared })).Options.VisualOptions!.Count == 0, "Empty account map clears all categories");
        Check(defaults["visualOptions"]!.AsObject().Count == 0 && defaults["visualDescriptions"] is null, "Empty account map is sent explicitly");
        Check((await client.SaveFormAsync(listed.FormId, listed.Name, listed.BaseFormId, listed.Layout, cleared)).Options.VisualOptions!.Count == 0, "Empty form map clears all categories");
        Check(form["brailleOptions"]!["visualOptions"]!.AsObject().Count == 0 && form["brailleOptions"]!["visualDescriptions"] is null, "Empty form map is sent explicitly");
        Check(calls.SequenceEqual(["GET /api/users/braille-options", "PUT /api/users/braille-options", "GET /api/users/braille-forms",
            "POST /api/users/braille-forms", "PUT /api/users/braille-options", "PATCH /api/users/braille-forms/form-1"]), "Settings routes and methods match V3.1");
    }

    private static async Task Jobs()
    {
        JsonNode? saved = null;
        var effective = Options();
        using var http = new HttpClient(new Handler(async request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/jobs")
            {
                Check(request.Method == HttpMethod.Post, "Upload method");
                var parts = ((MultipartFormDataContent)request.Content!).ToDictionary(p => p.Headers.ContentDisposition!.Name!.Trim('"'));
                Check(parts.ContainsKey("visualOptions") && !parts.ContainsKey("visualDescriptions"), "Upload includes numbered map only");
                Check(await parts["formId"].ReadAsStringAsync() == "form-1", "Upload preserves selected form inheritance");
                CheckWire(new JsonObject { ["visualOptions"] = JsonNode.Parse(await parts["visualOptions"].ReadAsStringAsync()) });
                return Ok(new { jobId = "job-1", totalPages = 1, status = "PENDING" });
            }
            if (path == "/api/jobs/job-1/options")
                return Ok(new { brailleOptions = effective });
            Check(request.Method == HttpMethod.Post && path == "/api/jobs/job-1/save", "Job save route");
            saved = JsonNode.Parse(await request.Content!.ReadAsStringAsync());
            return Ok(new { jobId = "job-1", savedPages = 1, failedPages = Array.Empty<int>() });
        }));
        var api = new SemojumApiClient(http); await api.LoginAsync("fixture", "fixture");
        var client = new JobClient(api);
        var upload = new DocumentSession { Options = JobClient.ReadOptions(JsonSerializer.SerializeToElement(Options())) };
        var created = await client.UploadAsync([new("sample.txt", Encoding.UTF8.GetBytes("점역"))], upload, formId: "form-1");
        var document = new DocumentSession { JobId = created.JobId, OwnerLoginId = "fixture", IsTextJob = true };
        document.Add(new EditorBlock { Id = 1, Page = 1, Source = "점역", Braille = "⠁" });
        upload.Options = upload.Options with { VisualOptions = [] };
        await client.ReadSettingsAsync(document, uploadSettings: upload); CheckPolicy(document.Options);
        await client.SaveAsync(SmjFile.Snapshot(document)); CheckWire(saved!["brailleOptions"]!);
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".smj");
        try
        {
            await SmjFile.SaveAsync(file, SmjFile.Snapshot(document));
            CheckPolicy((await SmjFile.LoadAsync(file)).Options);
        }
        finally { File.Delete(file); }
        // Switching a complete policy must explicitly clear categories because job saves merge.
        document.Options = VisualDescriptions.ReplaceForJob(document.Options,
            new BrailleOptions(VisualOptions: new() { ["table"] = new([5], 5) }));
        await client.SaveAsync(SmjFile.Snapshot(document));
        var policy = saved!["brailleOptions"]!["visualOptions"]!;
        Check(policy["image"]!["options"]!.AsArray().Count == 0 && policy["diagram"]!["options"]!.AsArray().Count == 0,
            "Switching forms clears old job restrictions explicitly");
        effective["visualOptions"] = new JsonObject();
        await client.ReadSettingsAsync(document, uploadSettings: upload);
        Check(document.Options.VisualOptions!.Count == 0, "Effective unrestricted server map replaces local selections");
    }
}
