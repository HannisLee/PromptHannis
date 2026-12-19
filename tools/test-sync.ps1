# Isolated sync regression tests. No production network, credentials or cache.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$test = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([Guid]::NewGuid().ToString()))
foreach ($name in 'CloudPrompt.cs','PromptSync.cs') {
    Copy-Item -LiteralPath (Join-Path $root "Source/History/$name") -Destination $test
}
@"
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework>
<Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
</Project>
"@ | Set-Content (Join-Path $test 'Test.csproj')
@"
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PromptHannis;

var folder = AppContext.BaseDirectory;
string stem = "20261218-010101-000";
File.WriteAllText(Path.Combine(folder, stem + "_实时转写.txt"), "本地");
var server = new Mock();
using var http = new HttpClient(server);
PromptSync Open() => new(folder, default, VoiceOptions.Load, http);
var client = Open();
void Check(bool value) { if (!value) throw new Exception(client.Status); }
async Task Wait()
{
    for (int i=0; i<500 && client.Running; i++) await Task.Delay(10);
    Check(!client.Running);
}
client.Refresh();
await Wait();
Check(client.PendingCount == 1);
client = Open();
server.Online = true;
client.Refresh();
await Wait();
Check(client.PendingCount == 0 && client.Items.Single().Content == "本地");
string id = client.Items.Single().Id;
server.Rows["prompt_external"] = client.Find(id)! with {Id="prompt_external", Favorite=true};
server.Rows["prompt_other"] = client.Find(id)! with {Id="prompt_other"};
server.Rows[id] = client.Find(id)! with {Favorite=true};
client.Refresh();
await Wait();
Check(client.Find(id)!.Favorite && client.Items.Count()==1 && Open().Find("prompt_external")==null);
Check(!File.ReadAllText(Path.Combine(folder,"prompts.json")).Contains("prompt_other"));
client.Edit(client.Find(id)!, "编辑");
await Wait();
Check(client.Find(id)!.Content == "编辑");
var extra = CloudPrompt.FromTranscript("20261218-020202-000","完整转写","新记录");
client.Record(extra);
await Wait();
Check(client.Items.Count()==2 && client.PendingCount==0);
server.Online = false;
client.Delete(client.Find(id)!);
await Wait();
client = Open();
Check(client.PendingCount==1 && client.Find(id)==null);
server.Online = true;
client.Refresh();
await Wait();
Check(client.PendingCount==0 && !server.Rows.ContainsKey(id));
server.Rows[extra.Id] = extra with {Content="网页编辑"};
client.Refresh();
await Wait();
Check(client.Find(extra.Id)!.Content=="网页编辑");
client.Delete(client.Find(extra.Id)!);
await Wait();
Check(server.Rows.Count==2 && server.Rows["prompt_external"].Favorite);
client = Open();
client.Refresh();
await Wait();
Check(!client.Items.Any() && client.PendingCount==0);
Console.WriteLine("PASS startup migration, offline/restart replay, project filtering, edit, POST, web pull, DELETE and no resurrection");
class Mock : HttpMessageHandler
{
    public bool Online;
    public Dictionary<string,CloudPrompt> Rows = new();
    readonly JsonSerializerOptions json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
    {
        if(!Online) throw new HttpRequestException();
        if(req.Headers.Authorization?.ToString()!="Bearer dummy") throw new Exception();
        var path=req.RequestUri!.AbsolutePath;
        JsonElement body=req.Content==null?default:await req.Content.ReadFromJsonAsync<JsonElement>(ct);
        if(path=="/relay/prompts/sync")
        {
            foreach(var p in body.GetProperty("items").Deserialize<CloudPrompt[]>(json)!) Rows[p.Id]=p;
            foreach(var id in body.GetProperty("deleted_ids").Deserialize<string[]>()!)Rows.Remove(id);
        }
        else if(req.Method==HttpMethod.Post)
        {
            var item=body.Deserialize<CloudPrompt>(json)!;
            Rows.Add(item.Id,item);
        }
        else if(req.Method==HttpMethod.Delete) Rows.Remove(path.Split('/')[3]);
        else if(req.Method==HttpMethod.Put)
        {
            string id=path.Split('/')[3];
            Rows[id]=path.EndsWith("/favorite")?Rows[id] with {Favorite=body.GetProperty("favorite").GetBoolean()}:
                Rows[id] with {Content=body.GetProperty("content").GetString()!};
        }
        return new(HttpStatusCode.OK){Content=JsonContent.Create(new{ok=true,prompts=Rows.Values.ToArray(),server_time="time"},options:json)};
    }
}
namespace PromptHannis
{
    internal record VoiceOptions(string Origin,string Key)
    {
        public static VoiceOptions Load()=>new("https://test.invalid","dummy");
    }
    static class TranscriptHistory
    {
        public static string Folder=>AppContext.BaseDirectory;
        public static string? Read(string stem,string kind)=>null;
    }
}
"@ | Set-Content (Join-Path $test 'Program.cs')
dotnet run --project (Join-Path $test 'Test.csproj') -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw 'Prompt sync regression failed.' }
