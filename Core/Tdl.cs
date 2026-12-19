using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Soroka;

public sealed partial class Tdl(Library db,Action<string>? log=null)
{
    const string Prefix="SOROKA ";
    public static string? BridgeMessage(string line)=>
        line.StartsWith(Prefix,StringComparison.Ordinal)?line[Prefix.Length..]:null;
    static readonly bool Windows=OperatingSystem.IsWindows();
    static readonly string Suffix=Windows?".exe":"";
    static readonly string Bridge=Path.Combine(AppContext.BaseDirectory,"tdl-soroka"+Suffix);
    // Keep this session separate from the user's global tdl.
    readonly string home=Path.Combine(db.Root,"tdl-check","client");
    string Marker=>Path.Combine(home,"connected");
    public bool Connected=>File.Exists(Marker);

    static async Task Extract(string dir,Action<string> progress,CancellationToken ct){
        const string version="0.20.4";
        var archive=Windows?"tdl_Windows_64bit.zip":"tdl_Linux_64bit.tar.gz";
        var expected=Windows?"3f219779c07a4be628c34491b9910c18a3b0a0ca0b0aa4f283bb83ab33b007c8":
            "be251adca3ff96c14fd0417f179e9ff119b8073ed3b3c0ac6fe43ec05ebbda77";
        var path=Path.Combine(AppContext.BaseDirectory,"tdl-"+version+(Windows?".zip":".tar.gz"));
        var cache=Path.Combine(Path.GetDirectoryName(dir)!,Path.GetFileName(path));
        if(!File.Exists(path))path=cache;
        if(!File.Exists(path)){
            path=Path.Combine(dir,archive);
            await Downloads.Fetch($"https://github.com/iyear/tdl/releases/download/v{version}/{archive}",path,expected,progress,ct);
        }
        await using var file=File.OpenRead(path);
        var sha=Convert.ToHexString(await SHA256.HashDataAsync(file,ct));
        if(!sha.Equals(expected,StringComparison.OrdinalIgnoreCase))throw new IOException("Неверная контрольная сумма tdl.");
        file.Position=0;
        var exe=Path.Combine(dir,"tdl"+Suffix);
        await using(var target=File.Create(exe)){
            if(Windows){
                using var zip=new ZipArchive(file,ZipArchiveMode.Read);
                var entry=zip.GetEntry("tdl.exe")??throw new InvalidDataException("В архиве отсутствует tdl.");
                await using var source=await entry.OpenAsync(ct);
                await source.CopyToAsync(target,ct);
            }else{
                using var tar=new TarReader(new GZipStream(file,CompressionMode.Decompress));
                TarEntry? entry;
                do{entry=await tar.GetNextEntryAsync(cancellationToken:ct);}
                while(entry!=null&&entry.Name is not ("tdl" or "./tdl"));
                if(entry?.DataStream==null)throw new InvalidDataException("В архиве отсутствует tdl.");
                await entry.DataStream.CopyToAsync(target,ct);
            }
        }
        Downloads.Executable(exe);
        if(Path.GetDirectoryName(path)==dir)File.Move(path,cache,true);
    }

    async Task<int> Run(string? argument,Action<string> progress,Func<Process,Task> read,CancellationToken ct){
        bool login=argument==null;
        if(!File.Exists(Bridge))throw new IOException("Нет расширения tdl. Установите Go и пересоберите приложение.");
        Directory.CreateDirectory(home);
        var dir=Directory.CreateDirectory(Path.Combine(home,Guid.NewGuid().ToString("N"))).FullName;
        try{
            progress("Проверяю tdl…");
            await Extract(dir,progress,ct);
            var extension=Directory.CreateDirectory(Path.Combine(home,".tdl","extensions","tdl-soroka")).FullName;
            var installed=Path.Combine(extension,Path.GetFileName(Bridge));
            await Task.Run(()=>{File.Copy(Bridge,installed,true);Downloads.Executable(installed);},ct);
            var info=new ProcessStartInfo(Path.Combine(dir,"tdl"+Suffix)){
                WorkingDirectory=dir,UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardOutput=true,RedirectStandardInput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8,StandardInputEncoding=new UTF8Encoding(false)
            };
            foreach(var key in info.Environment.Keys.Where(k=>k.StartsWith("TDL_",StringComparison.OrdinalIgnoreCase)).ToArray())
                info.Environment.Remove(key);
            info.Environment["USERPROFILE"]=info.Environment["HOME"]=home;
            info.Environment["TMP"]=info.Environment["TEMP"]=info.Environment["TMPDIR"]=dir;
            info.Environment["TDL_DEBUG"]="false";
            if(argument!=null&&Path.IsPathFullyQualified(argument))info.Environment["SOROKA_IMPORT"]="1";
            if(login&&Windows){
                info.FileName=Bridge;
                info.ArgumentList.Add("--qr-terminal");
            }else if(login){
                info.FileName="/usr/bin/script";
                foreach(var a in new[]{"-qefc","./tdl -n soroka login -T qr","/dev/null"})info.ArgumentList.Add(a);
            }else{
                foreach(var a in new[]{"-n","soroka","soroka",argument!})info.ArgumentList.Add(a);
                if(argument=="publish")info.ArgumentList.Add(dir);
            }
            ct.ThrowIfCancellationRequested();
            progress(login?"Получаю QR-код…":"Подключаюсь к Telegram…");
            using var process=Process.Start(info)??throw new IOException("Не удалось запустить tdl.");
            void Stop(){try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}}
            using var cancel=ct.Register(Stop);
            var errors=WatchErrors(process.StandardError,ct);
            try{
                await read(process);
                await process.WaitForExitAsync(ct);
                ct.ThrowIfCancellationRequested();
                return process.ExitCode;
            }finally{
                Stop();
                await process.WaitForExitAsync();
                if(await errors)Expired();
            }
        }finally{
            try{Directory.Delete(dir,true);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    static bool InvalidSession(string line)=>line.Contains("not authorized. please login first",StringComparison.OrdinalIgnoreCase)
        ||Regex.IsMatch(line,@"\b(AUTH_KEY_UNREGISTERED|SESSION_REVOKED|SESSION_EXPIRED)\b");
    static async Task<bool> WatchErrors(StreamReader reader,CancellationToken ct){
        bool expired=false;
        while(await reader.ReadLineAsync(ct) is string line)expired|=InvalidSession(line);
        return expired;
    }
    void Expired(){
        File.Delete(Marker);
        throw new IOException("Сеанс Telegram завершён. Подключитесь по QR-коду заново.");
    }
    public async Task Logout(Action<string> progress,CancellationToken ct){
        bool done=false;
        await Run("--logout",progress,async p=>{
            while(await p.StandardOutput.ReadLineAsync(ct) is string line){
                if(InvalidSession(line))Expired();
                if(BridgeMessage(line)=="logout")done=true;
            }
        },ct);
        if(!done)throw new IOException("Не удалось подтвердить выход. Проверьте раздел «Устройства» в Telegram.");
        File.Delete(Marker);
    }
}
