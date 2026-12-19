using Soroka;
using System.Net;
using System.Text;
using System.Text.Json;

int tests=0;
const string prompt="Опиши настроение.\nUse short tags.";
void Check(bool ok,string name){
    if(!ok)throw new Exception(name);
    Console.WriteLine("OK  "+name);tests++;
}
var example=new Post("A cute cat gives a funny reaction.","Милый кот забавно реагирует.","Cat Cute Reaction","#Кот, #Милый #Реакция");
const string target="#Cat #Cute #Reaction #Кот #Милый #Реакция — A cute cat gives a funny reaction. Милый кот забавно реагирует. Cat, cute, reaction. Кот, милый, реакция.";
Check(example.Caption()==target,"Bilingual sample, byte-for-byte");
Check((example with{EnWords="Kitty, fun"}).Caption().EndsWith("Kitty, fun. Кот, милый, реакция."),"Manual keyword override");
Check(Post.Tags("#кот Кот кот Рыжий_кот #Кот").SequenceEqual(["Кот","Рыжий_кот"]),"Hashtag normalization");
Check(example.Valid()&&!(example with{Ru=new string('Я',1040)}).Valid()&&!new Post().Valid(),"Caption limits");
var entities=Tdl.Hashtags("😺 "+target);
Check(entities.Length==6&&entities[3]==new Hashtag(3+target.IndexOf("#Кот",StringComparison.Ordinal),4),"Telegram UTF-16 entities");
Check(Tdl.Confirmation("sent 72")==72,"Store confirmed Telegram message ID");
Check(Tdl.BridgeMessage("SOROKA sent 72")=="sent 72"&&Tdl.BridgeMessage("SOROKA publisher_ready")=="publisher_ready"
    &&Tdl.BridgeMessage("log SOROKA sent 72")==null,"Exact Telegram bridge prefix without truncation");
foreach(var reply in new[]{"sent 0","sent -3","sent 22 extra","unknown",""}){
    try{Tdl.Confirmation(reply);Check(false,"Invalid confirmation");}
    catch(IOException e){Check(e is not NotPublished,"Ambiguous result requires manual check");}
}
foreach(var reply in new[]{"forbidden","upload_failed","invalid","wait 17"}){
    try{Tdl.Confirmation(reply);Check(false,"Invalid success");}
    catch(NotPublished){Check(true,"Known failure before delivery");}
}
Check(MediaTools.Duration("Duration: 00:00:02.58, start: 0.0000,")==2.58,"FFmpeg duration");
var root=Path.Combine(Path.GetTempPath(),"SorokaTest-"+Guid.NewGuid());
Directory.CreateDirectory(root);
try{
    var gif=Path.Combine(root,"кот кот.gif");
    await File.WriteAllBytesAsync(gif,Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw=="));
    var inbox=Directory.CreateDirectory(Path.Combine(root,"incoming")).FullName;
    var rows=Enumerable.Repeat(new string('█',45),22).Append(new string('▀',45)).ToArray();
    rows[2]="████▄▀"+new string('█',39);
    var qr=Tdl.DecodeQr(string.Join("\r\n",rows));
    Check(qr!=null&&qr[4,4]&&!qr[4,5]&&!qr[5,4]&&qr[5,5]&&!qr[0,44],"Terminal QR module polarity and odd last row");
    Check(Tdl.DecodeQr(string.Join("\n",rows[..20]))==null,"Incomplete QR ignored");
    using(var collection=new Library(Path.Combine(root,"other"))){
        var bridge=new Tdl(collection);
        var lines=new List<string>{"SOROKA saved 11","SOROKA queue 3 0"};
        for(int i=1;i<=10;i++){
            File.Copy(gif,Path.Combine(inbox,$"tg-{i}.gif"));
            lines.Add($"SOROKA ready tg-{i}.gif");
        }
        lines.Add("SOROKA stream_failed timeout");
        lines.Add("SOROKA result 10 0 1");
        var summary=await bridge.Receive(new StringReader(string.Join("\n",lines)),inbox,_=>{},()=>{},default);
        Check(summary==new ImportResult(11,1,9,1,3)&&collection.Items.Count==1,"Full batch, SHA duplicates and partial failure");
        try{
            await bridge.Receive(new StringReader("SOROKA ready ../tg-1.gif"),inbox,_=>{},()=>{},default);
            Check(false,"unsafe name");
        }catch(InvalidDataException){Check(true,"Reject unsafe paths");}
    }
    using(var collection=new Library(Path.Combine(root,"other"))){
        Check(collection.KnownDocuments().Count()==10,"Skip downloaded IDs on restart");
        File.Delete(collection.Items.Values.Single().File);
        Check(!collection.KnownDocuments().Any(),"Restore missing files");
    }
    string hash;
    using(var db=new Library(root)){
        Check(!db.Settings.CanOpen(false)&&!db.Settings.CanOpen(true),"FFmpeg alone cannot bypass onboarding");
        db.Configure(db.Settings with{Model=Choice.Models[2].Id,Prompt=prompt});
    }
    using(var db=new Library(root)){
        Check(db.Settings.Prompt==prompt,"Custom prompt persists across restarts");
        Check(!db.Settings.CanOpen(true),"Incomplete setup remains locked on restart");
        Check(new Preferences(Onboarded:true).CanOpen(true),"Manual mode without Telegram or model");
        var one=await db.Add(gif);
        hash=one!.Hash;
        Check(File.Exists(one.File)&&one.State==Stage.Waiting,"Import and owned media copy");
        var second=await db.Add(gif,"tg-1");Check(second==null&&db.Items.Count==1&&db.Items[hash].Remote=="tg-1","Telegram and disk duplicate");
        db.Save(one with{State=Stage.Sending,Post=example});
        db.Save(one with{Hash="running",State=Stage.Working});
        db.Save(one with{Hash="sent",State=Stage.Sent,Chat=-5,Message=567});
        db.Configure(new Preferences(Choice.Models[2].Id,-42,"Канал",true,Account:123));
    }
    using(var db=new Library(root)){
        Check(db.Settings.CanOpen(true)&&!db.Settings.CanOpen(false),"Completed setup persists and requires media tools");
        Check(db.Items[hash].State==Stage.Check&&db.Items["running"].State==Stage.Waiting,"Safe queue recovery");
        Check(db.Items["sent"].State==Stage.Sent&&db.Items["sent"].Message==567,"Confirmed delivery persisted");
        Check(db.Settings.Title=="Канал"&&db.Items[hash].Post==example,"Database round trip");
        Check(db.Items[hash].Matches("cute кот #РЕАКЦИЯ")&&!db.Items[hash].Matches("собака"),"Multilingual filter");
    }
    var legacy=JsonSerializer.Deserialize<Preferences>("""{"Onboarded":true}""")!;
    Check(Models.EffectivePrompt(legacy.Prompt)==Models.DefaultPrompt&&Models.EffectivePrompt("  ")==Models.DefaultPrompt,"Legacy profile and empty prompt use default");
    var fake=new Fake();
    using var ai=new Models(root,x=>x,fake);
    var installed=await ai.Installed(default);
    Check(installed!=null&&installed.Contains(Choice.Models[1].Id)&&!installed.Contains(Choice.Models[2].Id),"Match installed Ollama variant including quantization");
    await ai.Install(Choice.Models[1],_=>{},default);
    Check(fake.Pulls==0,"Selecting an installed model skips pull");
    await ai.Install(Choice.Models[2],_=>{},default);
    Check(fake.Pulls==1,"Missing model is downloaded");
    var result=await ai.Describe(Choice.Models[2].Id,[[1],[2],[3]],default);
    Check(result.Caption()==target&&fake.Prompt==Models.DefaultPrompt,"Ollama simulated structured response");
    result=await ai.Describe(Choice.Models[2].Id,[[1]],default,prompt);
    Check(result.Caption()==target&&fake.Prompt==prompt,"Custom prompt with a single contact sheet and bilingual schema");
    fake.Offline=true;
    Check(await ai.Installed(default)==null,"Unknown inventory without Ollama");
    var engine=Path.Combine(root,"engine",OperatingSystem.IsWindows()?"ollama.exe":"bin/ollama");
    Directory.CreateDirectory(Path.GetDirectoryName(engine)!);
    File.WriteAllText(engine,"");
    var models=Path.Combine(root,"models");
    var manifest=Directory.CreateDirectory(Path.Combine(models,"manifests","registry.ollama.ai","library","qwen3.5")).FullName;
    var blob=Path.Combine(Directory.CreateDirectory(Path.Combine(models,"blobs")).FullName,"sha256-"+new string('a',64));
    var part=new{digest="sha256:"+new string('a',64),size=3};
    File.WriteAllText(Path.Combine(manifest,"2b-q4_K_M"),JsonSerializer.Serialize(new{config=part,layers=new[]{part}}));
    File.WriteAllBytes(blob,[1,2]);
    Check((await ai.Installed(default))?.Count==0,"Ignore partial local model");
    File.WriteAllBytes(blob,[1,2,3]);
    Check((await ai.Installed(default))?.SetEquals([Choice.Models[1].Id])==true,"Find bundled model with Ollama stopped");
    fake.Offline=false;
    fake.Tags="""{"models":[]}""";
    Check((await ai.Installed(default))?.Count==0,"Running server takes priority over local storage");
    fake.Tags="{}";
    Check(await ai.Installed(default)==null,"Invalid model list is not an empty inventory");
    // Optional integration run. The caller owns a new, disposable GUI profile.
    if(args is ["--media-smoke",var profile]){
        if(Directory.Exists(profile))throw new IOException("Для проверки нужна новая папка профиля.");
        using var demo=new Library(profile);
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var ct=timeout.Token;
        var media=new MediaTools(profile);
        string exe=Path.Combine(profile,OperatingSystem.IsWindows()?"ffmpeg.exe":"ffmpeg");
        if(Environment.GetEnvironmentVariable("SOROKA_TEST_FFMPEG") is {Length:>0} local){
            File.Copy(local,exe);
            Downloads.Executable(exe);
        }else await media.Install(_=>{},ct);
        var fixture=Path.Combine(root,"Анимация 1.gif");
        var start=new System.Diagnostics.ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true};
        foreach(var arg in new[]{"-nostdin","-v","error","-f","lavfi","-i","testsrc=size=96x64:rate=8:duration=1",fixture})
            start.ArgumentList.Add(arg);
        using(var make=System.Diagnostics.Process.Start(start)!){
            try{await make.WaitForExitAsync(ct);}
            finally{if(!make.HasExited)make.Kill(true);}
            Check(make.ExitCode==0,"FFmpeg generates an animated GIF");
        }
        var clip=(await demo.Add(fixture))!;
        Check(new FileInfo(await media.Poster(clip,ct)).Length>0,"GIF poster");
        Check((await media.Frames(clip,false,ct)).Images.Length>1 && (await media.Sheet(clip,ct)).Length>0,"Frames and contact sheet");
        var video=await media.ForSend(clip,ct);
        Check(video.Width==96&&video.Height==64&&video.Duration>0,"Silent MP4 preparation");
        var mp4=(await demo.Add(video.Path))!;
        Check((await media.Frames(mp4,true,ct)).Images.Length>1,"MP4 import and playback frames");
        demo.Configure(new Preferences(Onboarded:true));
    }
    Console.WriteLine($"{tests} checks passed");
}finally{Directory.Delete(root,true);}

sealed class Fake:HttpMessageHandler{
    public bool Offline;
    public int Pulls;
    public string? Prompt;
    public string Tags="""{"models":[{"name":"qwen3.5:2b-q4_k_m"},{"model":"qwen3.5:4b"}]}""";
    static HttpResponseMessage Reply(string json)=>new(HttpStatusCode.OK){Content=new StringContent(json,Encoding.UTF8,"application/json")};
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token){
        if(Offline)throw new HttpRequestException(HttpRequestError.ConnectionError);
        switch(req.RequestUri!.AbsolutePath){
            case "/api/version":return Reply("{}");
            case "/api/tags":return Reply(Tags);
            case "/api/pull":Pulls++;return Reply("""{"status":"success"}""");
        }
        var json=JsonSerializer.Deserialize<JsonElement>(await req.Content!.ReadAsStringAsync(token));
        var message=json.GetProperty("messages")[0];
        Prompt=message.GetProperty("content").GetString();
        var images=message.GetProperty("images");
        if(req.RequestUri!.Host!="127.0.0.1"||images[0].GetString()!="AQ=="||(images.GetArrayLength()>1&&images[2].GetString()!="Aw==")||
            json.GetProperty("stream").GetBoolean()||json.GetProperty("format").GetProperty("required").GetArrayLength()!=4)
            throw new Exception("Bad model request");
        var content=JsonSerializer.Serialize(new{en="A cute cat gives a funny reaction.",ru="Милый кот забавно реагирует.",tagsEn=new[]{"cat","cute","reaction"},tagsRu=new[]{"кот","милый","реакция"}});
        return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{message=new{content}}),Encoding.UTF8,"application/json")};
    }
}
