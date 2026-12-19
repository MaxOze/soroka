using System.Text.RegularExpressions;

namespace Looplet;

public record ImportResult(int Total,int Added,int Skipped,int Failed,int Parallel);

public sealed partial class Tdl
{
    public async Task<ImportResult> Import(Action<string> progress,Action refresh,CancellationToken ct){
        var dir=Directory.CreateDirectory(Path.Combine(db.Root,"incoming",Guid.NewGuid().ToString("N"))).FullName;
        try{
            await File.WriteAllLinesAsync(Path.Combine(dir,"known"),db.KnownDocuments(),ct);
            ImportResult? result=null;
            await Run(dir,progress,async p=>result=await Receive(p.StandardOutput,dir,progress,refresh,ct),ct);
            return result??throw new IOException("Не удалось получить список GIF. Проверьте подключение к Telegram.");
        }finally{
            try{Directory.Delete(dir,true);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    public async Task<ImportResult?> Receive(TextReader reader,string dir,Action<string> progress,Action refresh,CancellationToken ct){
        int total=-1,parallel=1,added=0,duplicates=0,known=0,bad=0,errors=0;
        ImportResult? result=null;
        while(await reader.ReadLineAsync(ct) is string line){
            ct.ThrowIfCancellationRequested();
            if(InvalidSession(line))Expired();
            if(!line.StartsWith("LOOPLET ",StringComparison.Ordinal))continue;
            if(Regex.IsMatch(line,@"^LOOPLET (limits [0-9]+ [0-9]+|queue [0-9]+ [0-9]+|wait [0-9]+|(?:list|stream|file)_failed (?:network|timeout|other|rpc|DC_ID_INVALID|FILE_MIGRATE|FILE_REFERENCE_EXPIRED|FLOOD_WAIT))\z"))
                log?.Invoke(line);
            switch(line.Split(' ')){
                case [_,"saved",var count] when int.TryParse(count,out total):continue;
                case [_,"queue",var limit,var skipped] when int.TryParse(limit,out parallel)&&int.TryParse(skipped,out known):break;
                case [_,"wait",var seconds] when int.TryParse(seconds,out int delay):
                    progress($"Telegram запросил паузу на {delay} с. Продолжу автоматически.");
                    continue;
                case [_,"stream_failed" or "file_failed",_]:errors++;break;
                case [_,"ready",var file]:
                    var match=Regex.Match(file,@"^tg-(-?[0-9]+)\.(gif|mp4)\z");
                    if(!match.Success||!long.TryParse(match.Groups[1].Value,out long id)||id==0)throw new InvalidDataException("Некорректный файл tdl.");
                    var path=Path.Combine(dir,file);
                    try{
                        if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))throw new IOException();
                        if(await db.Add(path,document:id)==null)duplicates++;
                        else added++;
                    }catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException){
                        bad++;log?.Invoke($"local import_failed {e.GetType().Name} {e.HResult:X}");
                    }
                    ct.ThrowIfCancellationRequested();
                    if(added<=3||(added+duplicates+bad)%5==0)refresh();
                    break;
                case [_,"result",var received,var ignored,var failed] when int.TryParse(received,out int n)
                    && int.TryParse(ignored,out int skip)&&int.TryParse(failed,out int failures)
                    &&n==added+duplicates+bad&&n+skip+failures==total:
                    result=new(total,added,skip+duplicates,failures+bad,parallel);
                    continue;
                default:continue;
            }
            progress($"Telegram  ·  {known+added+duplicates+bad+errors} из {total}  ·  Добавлено {added}  ·  До {parallel} одновременно");
        }
        return result;
    }
}
