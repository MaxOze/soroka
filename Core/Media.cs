using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Net.Http.Json;

namespace Looplet;

public static class Downloads
{
    static readonly HttpClient Net=new(){ Timeout=TimeSpan.FromHours(2) };
    static Downloads(){Net.DefaultRequestHeaders.UserAgent.ParseAdd("Looplet/0.1");}
    public static async Task<JsonElement> Get(string url,CancellationToken ct)=>await Net.GetFromJsonAsync<JsonElement>(url,ct);
    public static async Task Fetch(string url,string path,string sha,Action<string> progress,CancellationToken ct)
    {
        if(!url.StartsWith("https://",StringComparison.Ordinal)||sha.Length!=64)throw new IOException("Нет контрольной суммы загрузки.");
        using var resp=await Net.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,ct);
        resp.EnsureSuccessStatusCode();
        await using var source=await resp.Content.ReadAsStreamAsync(ct);
        await using var destination=File.Create(path);
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer=new byte[131072];long previous=-1;
        while(true){
            int n=await source.ReadAsync(buffer,ct); if(n==0)break;
            await destination.WriteAsync(buffer.AsMemory(0,n),ct);hash.AppendData(buffer,0,n);
            long mb=destination.Position/1048576;
            if(previous!=mb){progress($"Загружено {mb} / {resp.Content.Headers.ContentLength/1048576} МБ"); previous=mb;}
        }
        if(!Convert.ToHexString(hash.GetHashAndReset()).Equals(sha,StringComparison.OrdinalIgnoreCase))throw new IOException("Ошибка контрольной суммы. Попробуйте снова.");
    }
    public static void Executable(string path){
        if(!OperatingSystem.IsWindows()) File.SetUnixFileMode(path,File.GetUnixFileMode(path)|UnixFileMode.UserExecute);
    }
}
public sealed class MediaTools(string root)
{
    readonly string exe=Path.Combine(root,OperatingSystem.IsWindows()?"ffmpeg.exe":"ffmpeg");
    readonly SemaphoreSlim slots=new(2);
    public bool Installed=>File.Exists(exe);
    public async Task Install(Action<string> progress,CancellationToken ct){
        if(Installed)return;
        var list=await Downloads.Get("https://pypi.org/pypi/imageio-ffmpeg/0.6.0/json",ct);
        bool win=OperatingSystem.IsWindows();
        string suffix=win?"win_amd64.whl":"manylinux2014_x86_64.whl";
        string sha=win?"02fa47c83703c37df6bfe4896aab339013f62bf02c5ebf2dce6da56af04ffc0a":"c7e46fcec401dd990405049d2e2f475e2b397779df2519b544b8aab515195282";
        var url=list.GetProperty("urls").EnumerateArray().Single(x=>x.GetProperty("filename").GetString()!.EndsWith(suffix)).GetProperty("url").GetString()!;
        string tmp=exe+".zip";
        try{
            await Downloads.Fetch(url,tmp,sha,progress,ct);
            using var zip=ZipFile.OpenRead(tmp);
            var entry=zip.Entries.Single(x=>x.Name.StartsWith("ffmpeg-") && x.Length>1000000);
            entry.ExtractToFile(exe+".new",true);
            Downloads.Executable(exe+".new");
            File.Move(exe+".new",exe,true);
        }finally{File.Delete(tmp);}
    }
    async Task<string> Run(string file,CancellationToken ct,params string[] args){
        if(!Installed)throw new IOException("Откройте настройки и установите FFmpeg.");
        await slots.WaitAsync(ct);
        try{
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromMinutes(3));
            var info=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
            foreach(var v in new[]{"-nostdin","-hide_banner","-nostats","-y","-protocol_whitelist","file,pipe","-threads","2","-i",file,"-an","-sn","-dn"}.Concat(args))info.ArgumentList.Add(v);
            using var p=Process.Start(info)!;
            var log=p.StandardError.ReadToEndAsync();
            try{await p.WaitForExitAsync(limit.Token);}catch{if(!p.HasExited)p.Kill(true);throw;}
            var text=await log;
            if(p.ExitCode!=0) throw new InvalidDataException("FFmpeg не смог прочитать анимацию. "+string.Join(" ",text.Split('\n',StringSplitOptions.RemoveEmptyEntries).TakeLast(2)));
            return text;
        }finally{slots.Release();}
    }
    public async Task<string> Poster(Clip c,CancellationToken ct){
        var path=Path.Combine(root,"preview",c.Hash+".jpg");
        if(File.Exists(path))return path;
        var tmp=path+Guid.NewGuid()+".jpg";
        try{
            await Run(c.File,ct,"-vf","scale=340:220:force_original_aspect_ratio=decrease","-frames:v","1","-q:v","4",tmp);
            File.Move(tmp,path,true);return path;
        }finally{File.Delete(tmp);}
    }
    public static double Duration(string log){
        var m=Regex.Match(log,@"Duration:\s*(\d+:\d+:\d+(?:\.\d+)?)");
        return m.Success && TimeSpan.TryParse(m.Groups[1].Value,CultureInfo.InvariantCulture,out var t) ? Math.Clamp(t.TotalSeconds,0.1,120) : 4;
    }
    public async Task<(byte[][] Images,double Interval)> Frames(Clip c,bool preview,CancellationToken ct)
    {
        string work=Path.Combine(root,"preview",Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try{
            var log=await Run(c.File,ct,"-frames:v","1","-f","null","-");
            double duration=Duration(log);
            int count=preview?Math.Clamp((int)(duration*12),2,144):8;
            var rate=(count/duration).ToString("F6",CultureInfo.InvariantCulture);
            int side=preview?480:384;
            await Run(c.File,ct,"-vf",$"fps={rate}:round=up,scale={side}:{side}:force_original_aspect_ratio=decrease",
                "-frames:v",count.ToString(),"-q:v","4",Path.Combine(work,"%04d.jpg"));
            var data=Directory.GetFiles(work,"*.jpg").Order().Select(File.ReadAllBytes).ToArray();
            if(data.Length==0)throw new InvalidDataException("Не удалось извлечь кадры.");
            return(data,duration*1000/data.Length);
        }finally{Directory.Delete(work,true);}
    }
    public async Task<byte[]> Sheet(Clip c,CancellationToken ct){
        var tmp=Path.Combine(root,"preview",Guid.NewGuid()+".jpg");
        try{
            var log=await Run(c.File,ct,"-frames:v","1","-f","null","-");
            string rate=(6/Duration(log)).ToString("F6",CultureInfo.InvariantCulture);
            await Run(c.File,ct,"-vf",$"fps={rate}:round=up,scale=320:320:force_original_aspect_ratio=decrease,tile=3x2","-frames:v","1",tmp);
            return await File.ReadAllBytesAsync(tmp,ct);
        }finally{File.Delete(tmp);}
    }
    public async Task<Animation> ForSend(Clip c,CancellationToken ct){
        string path=Path.Combine(root,"preview",c.Hash+".mp4");
        if(!File.Exists(path)){
            var tmp=path+".tmp.mp4";
            try{
                await Run(c.File,ct,"-map","0:v:0","-vf","scale=trunc(iw/2)*2:trunc(ih/2)*2","-c:v","libx264","-pix_fmt","yuv420p","-threads","2","-crf","19","-preset","veryfast","-movflags","+faststart",tmp);
                File.Move(tmp,path,true);
            }finally{File.Delete(tmp);}
        }
        var log=await Run(path,ct,"-frames:v","1","-vf","showinfo","-f","null","-");
        var size=Regex.Match(log,@"Parsed_showinfo[^\r\n]*\bs:(\d+)x(\d+)");
        if(!size.Success)throw new InvalidDataException("Не удалось определить размеры видео.");
        return new Animation(path,int.Parse(size.Groups[1].Value),int.Parse(size.Groups[2].Value),Duration(log));
    }
}
