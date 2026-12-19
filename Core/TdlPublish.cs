using System.Text.Json;
using System.Text.RegularExpressions;

namespace Looplet;

public record Destination(long Id,string Title)
{
    public override string ToString()=>Title+"  ·  "+Id;
}
public record Dialogs(long Account,Destination[] Chats);
public record Animation(string Path,int Width,int Height,double Duration);
public record Hashtag(int Offset,int Length);
public sealed class NotPublished(string reason):IOException(reason);

public sealed partial class Tdl
{
    // Match indices in .NET strings are UTF-16 code units, as required by Telegram.
    public static Hashtag[] Hashtags(string caption)=>Regex.Matches(caption,@"(?<!\w)#[\p{L}\d_\p{M}]+")
        .Select(m=>new Hashtag(m.Index,m.Length)).ToArray();

    async Task<string> Reply(TextReader reader,CancellationToken ct){
        while(await reader.ReadLineAsync(ct) is {} line){
            if(line.StartsWith("LOOPLET ",StringComparison.Ordinal))return line[8..];
            if(InvalidSession(line))Expired();
        }
        throw new IOException("Нет ответа от Telegram. Проверьте подключение.");
    }
    public async Task<Dialogs> Chats(Action<string> progress,CancellationToken ct){
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromMinutes(2));
        Dialogs? result=null;
        await Run("dialogs",progress,async p=>{
            var line=await Reply(p.StandardOutput,limit.Token);
            if(!line.StartsWith("dialogs ",StringComparison.Ordinal))return;
            try{result=JsonSerializer.Deserialize<Dialogs>(line[8..],JsonSerializerOptions.Web);}
            catch(JsonException){throw new IOException("Не удалось прочитать список чатов.");}
        },limit.Token);
        if(result is not {Account:>0,Chats:not null})throw new IOException("Не удалось получить список чатов.");
        return result;
    }

    public static long Confirmation(string reply){
        switch(reply.Split(' ')){
            case ["sent",var id] when int.TryParse(id,out int message)&&message>0:return message;
            case ["forbidden"]:throw new NotPublished("Нет прав на публикацию GIF в этом чате.");
            case ["upload_failed"]:throw new NotPublished("Не удалось загрузить файл в Telegram.");
            case ["invalid"]:throw new NotPublished("Проверьте файл и подпись.");
            case ["wait",var delay] when int.TryParse(delay,out int seconds)&&seconds>0:
                throw new NotPublished($"Telegram просит подождать {seconds} с перед следующей отправкой.");
            default:throw new IOException("Telegram не подтвердил отправку.");
        }
    }

    // One extension process for the batch. No caption, chat or account appears in process arguments.
    public async Task WithPublisher(long account,long chat,Action<string> progress,
        Func<Func<Animation,Post,Task<long>>,Task> batch,CancellationToken ct){
        if(!Connected||account<=0||chat==0)throw new IOException("Подключите Telegram и выберите чат.");
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromMinutes(2));
        await Run("publish",progress,async p=>{
            var dir=p.StartInfo.WorkingDirectory;
            async Task Write(object item){
                var tmp=Path.Combine(dir,"next.tmp");
                await File.WriteAllBytesAsync(tmp,JsonSerializer.SerializeToUtf8Bytes(item),limit.Token);
                limit.Token.ThrowIfCancellationRequested();
                File.Move(tmp,Path.Combine(dir,"next.json"));
            }
            await Write(new{Account=account,Chat=chat});
            switch(await Reply(p.StandardOutput,limit.Token)){
                case "publisher_ready":break;
                case "account_changed":throw new IOException("Сменился аккаунт. Выберите чат заново.");
                default:throw new IOException("Чат недоступен. Проверьте права и выберите чат заново.");
            }
            limit.CancelAfter(Timeout.InfiniteTimeSpan);
            await batch(async (video,post)=>{
                if(!post.Valid())throw new NotPublished("Проверьте подпись.");
                var caption=post.Caption();
                limit.CancelAfter(TimeSpan.FromMinutes(6));
                try{
                    await Write(new{video.Path,video.Width,video.Height,video.Duration,Caption=caption,Tags=Hashtags(caption)});
                    return Confirmation(await Reply(p.StandardOutput,limit.Token));
                }finally{limit.CancelAfter(Timeout.InfiniteTimeSpan);}
            });
            limit.CancelAfter(TimeSpan.FromSeconds(15));
            await Write(new{Path=""});
        },limit.Token);
    }
}
