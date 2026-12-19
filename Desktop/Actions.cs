namespace Looplet;

public sealed partial class Home
{
    string? editing;
    async Task Pick(){
        if(!unlocked)return;
        try{
            var files=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{
                Title="Добавить в коллекцию",AllowMultiple=true,FileTypeFilter=[new FilePickerFileType("GIF и MP4"){Patterns=["*.gif","*.mp4","*.GIF","*.MP4"]}]
            });
            if(files.Count>0)await ImportFiles(files.Select(x=>x.TryGetLocalPath()).OfType<string>().ToArray());
        }catch(Exception e){Note(Brief(e),true);}
    }
    async Task ImportFiles(string[] paths){
        if(!unlocked)return;
        if(importing||sending){Note("Сначала завершите текущую операцию.");return;}
        importing=true;operation=new();int added=0,skipped=0,bad=0;string issue="";
        try{
            foreach(var path in paths){
                if(operation.IsCancellationRequested||closed)break;
                try{if(await db.Add(path)==null)skipped++;else added++;}
                catch(Exception e){bad++;issue=Brief(e);CheckLog("import_failed "+e.GetType().Name);}
                if((added+skipped+bad)%10==0)Refresh();
                Note($"Импорт  ·  {added+skipped+bad} / {paths.Length}");
            }
            CheckLog($"added={added} duplicate={skipped} failed={bad}");
            Note($"Добавлено {added}   ·   Повторов {skipped}   ·   Ошибок {bad}   {issue}",bad>0);
        }finally{importing=false;operation.Dispose();operation=null;Refresh();Pump();}
    }
    async Task ImportSaved(){
        if(!unlocked)return;
        if(importing||sending)return;
        if(!tdl.Connected)await Account();
        if(closed||sending||importing||!tdl.Connected)return;
        importing=true;operation=new();Refresh();
        CheckLog("tdl import");
        try{
            var result=await tdl.Import(s=>Note(s),()=>Refresh(),operation.Token);
            CheckLog($"saved={result.Total} parallel={result.Parallel} added={result.Added} skipped={result.Skipped} errors={result.Failed}");
            Note($"Всего {result.Total}   ·   Добавлено {result.Added}   ·   Пропущено {result.Skipped}   ·   Ошибок {result.Failed}",result.Failed>0);
        }catch(OperationCanceledException){Note("Импорт остановлен. Загруженные GIF сохранены.");CheckLog("tdl cancelled");}
        catch(Exception e){Note(Brief(e),true);CheckLog("tdl failed "+e.GetType().Name);}
        finally{importing=false;operation.Dispose();operation=null;Refresh();Pump();}
    }
    async Task<Post> Analyze(Clip clip,string model,CancellationToken ct){
        var prompt=db.Settings.Prompt;
        var frames=await media.Frames(clip,false,ct);
        try{return await models.Describe(model,frames.Images,ct,prompt);}
        catch(IOException e) when(e.Message.Contains("image",StringComparison.OrdinalIgnoreCase)&&frames.Images.Length>1){
            var sheet=await media.Sheet(clip,ct);
            return await models.Describe(model,[sheet],ct,prompt);
        }
    }
    async void Pump(){
        if(!unlocked||processing||closed||configuring||db.Settings.Paused||db.Settings.Model==""||!media.Installed)return;
        processing=true;
        try{
            while(!closed&&!db.Settings.Paused&&!configuring){
                var c=db.Items.Values.Where(x=>x.State==Stage.Waiting&&x.Hash!=editing).OrderBy(x=>x.Added).FirstOrDefault();
                if(c==null)break;
                var ct=life.Token;
                await models.Start(ct);
                if(closed||configuring||db.Settings.Paused||db.Items[c.Hash]!=c||editing==c.Hash)continue;
                db.Save(c with{State=Stage.Working,Issue=""});Refresh();
                try{
                    var watch=Stopwatch.StartNew();
                    var p=await Analyze(c,db.Settings.Model,ct);
                    if(closed)break;
                    db.Save(c with{State=Stage.Ready,Post=p,Issue=""});
                    Note($"Готово за {watch.Elapsed.TotalSeconds:F1} с   ·   {c.Name}");
                }catch(Exception e) when(!closed){
                    db.Save(c with{State=Stage.Error,Issue=Brief(e)});
                    if(e is HttpRequestException or TaskCanceledException){db.Configure(db.Settings with{Paused=true});Note("Модель недоступна. Очередь приостановлена.",true);}
                }
                Refresh();
            }
        }catch(Exception e){if(!closed)Note(Brief(e),true);}
        finally{processing=false;Refresh();}
    }
    async Task Publish(){
        if(!unlocked||sending||importing)return;
        if(!tdl.Connected||db.Settings.Chat==0||db.Settings.Account==0){
            await Account();
            if(!closed&&tdl.Connected&&db.Settings.Chat!=0)Note("Проверьте выбранный чат и нажмите «Отправить все».");
            return;
        }
        var target=db.Settings;
        var batch=db.Items.Values.Where(c=>c.State==Stage.Ready&&c.Post.Valid()).OrderBy(c=>c.Added).ToArray();
        if(batch.Length==0)return;
        sending=true;operation=new();Refresh();
        var ct=operation.Token;
        int done=0;
        try{
            await tdl.WithPublisher(target.Account,target.Chat,s=>Note(s),async sendOne=>{
                foreach(var clip in batch){
                    ct.ThrowIfCancellationRequested();
                    if(closed||db.Items[clip.Hash]!=clip||editing==clip.Hash)continue;
                    Note($"Подготовка  ·  {done+1} / {batch.Length}  ·  {target.Title}");
                    Animation video;
                    try{video=await media.ForSend(clip,ct);}
                    catch(Exception e) when(!ct.IsCancellationRequested){
                        if(!closed&&db.Items[clip.Hash]==clip&&editing!=clip.Hash)
                            db.Save(clip with{State=Stage.Error,Issue=Brief(e)});
                        throw;
                    }
                    ct.ThrowIfCancellationRequested();
                    if(closed||db.Items[clip.Hash]!=clip||editing==clip.Hash)continue;
                    var current=clip with{State=Stage.Sending,Chat=target.Chat,Issue=""};
                    db.Save(current);Refresh();
                    Note($"Публикация  ·  {done+1} / {batch.Length}  ·  {target.Title}");
                    try{
                        long id=await sendOne(video,clip.Post);
                        if(closed)return;
                        db.Save(current with{State=Stage.Sent,Message=id});done++;
                    }catch(NotPublished e){
                        if(!closed)db.Save(clip with{State=Stage.Error,Issue=Brief(e)});
                        throw;
                    }catch(Exception e){
                        if(!closed)db.Save(current with{State=Stage.Check,Issue="Проверьте чат перед повтором. "+Brief(e)});
                        throw;
                    }
                    Refresh();
                    if(done<batch.Length)await Task.Delay(1500,ct);
                }
            },ct);
            if(!closed)Note($"Отправлено {done} из {batch.Length}  ·  {target.Title}");
        }catch(Exception e){if(!closed)Note("Отправка остановлена. "+Brief(e),true);}
        finally{sending=false;operation.Dispose();operation=null;Refresh();}
    }
    async Task Edit(Clip c){
        if(!unlocked)return;
        if(c.State is Stage.Working or Stage.Sending){Note("Карточка станет доступна после завершения операции.");return;}
        editing=c.Hash;
        var w=Dialog("Карточка GIF",890,660);
        var picture=new Image{Height=270,Stretch=Stretch.Uniform};
        var en=Field("Cat, Cute, Reaction",c.Post.EnTags);
        var ru=Field("Кот, Милый, Реакция",c.Post.RuTags);
        var eng=Field("What happens in this GIF?",c.Post.En,true);
        var rus=Field("Что происходит в гифке?",c.Post.Ru,true);
        var kw1=Field("Автоматически из тегов EN",c.Post.EnWords);
        var kw2=Field("Автоматически из тегов RU",c.Post.RuWords);
        var message=Label("",13,Text);
        var count=Label("",12);var error=Label(c.Issue,13,Warn);
        Post Read()=>new(eng.Text?.Trim()??"",rus.Text?.Trim()??"",en.Text??"",ru.Text??"",kw1.Text??"",kw2.Text??"");
        var save=Btn(c.State==Stage.Check?"Проверил, можно отправить":"Сохранить",()=>{
            var post=Read();
            if(!post.Valid()){error.Text="Добавьте описание и теги на обоих языках. Лимит подписи — 1024 символа.";return;}
            db.Save(c with{Post=post,State=c.State==Stage.Sent?Stage.Sent:Stage.Ready,Issue=""});w.Close();
        },true);
        void Preview(){
            var post=Read();message.Text=post.Caption();count.Text=$"{message.Text.Length} / 1024";
            count.Foreground=Paint(message.Text.Length>1024?Warn:Muted);
        }
        foreach(var f in new[]{en,ru,eng,rus,kw1,kw2})f.TextChanged+=(_,_)=>Preview();
        Preview();
        var redo=Btn("Анализ заново",()=>{
            if(db.Settings.Model==""){error.Text="Выберите модель в настройках.";return;}
            db.Save(c with{State=Stage.Waiting,Issue=""});w.Close();
        });
        redo.IsVisible=c.State is not (Stage.Sent or Stage.Check);
        var mark=Btn("Уже отправлено",()=>{db.Save(c with{State=Stage.Sent,Issue=""});w.Close();});
        mark.IsVisible=c.State==Stage.Check;
        var left=Col(8,Well(picture,Black),Line(c.Name,13,Text),
            Box(Line("Предпросмотр публикации",13,White,true),Blue,4),
            Well(Col(7,Line(db.Settings.Title==""?"Telegram":db.Settings.Title,13,Blue,true),message,count),White,9),error);
        Grid Pair(Control english,Control russian)=>GridOf("34,*","Auto,5,Auto",
            Line("EN"),Well(english),new Border(),new Border(),Line("RU"),Well(russian));
        var right=Col(9,Label("Теги",13,Text,true),Label("Разделяйте теги запятыми или пробелами. Слова внутри тега соединяйте знаком подчёркивания.",13),
            Pair(en,ru),Label("Описание",13,Text,true),Pair(eng,rus),Label("Ключевые слова",13,Text,true),Pair(kw1,kw2),
            Label(c.State==Stage.Sent?"Изменения сохранятся только в локальной коллекции.":"Пустые поля заполняются из тегов.",12));
        var columns=GridOf("*,18,1.15*","Auto",left,new Border(),right);
        var actions=GridOf("*,Auto","Auto",Line(Status(c.State),13,Tone(c.State),true),Row(8,redo,mark,save,Btn("Отмена",w.Close)));
        actions.Margin=new Thickness(0,8,0,0);
        w.Body=Box(GridOf("*","*,Auto,Auto",new ScrollViewer{Content=columns,Margin=new Thickness(0,0,0,10)},Rule(),actions),PanelBg,12);
        w.MinWidth=720;
        using var cts=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        var timer=new DispatcherTimer();List<Bitmap> frames=[];
        w.Opened+=async (_,_)=>{
            try{
                var result=await media.Frames(c,true,cts.Token);
                if(cts.IsCancellationRequested)return;
                foreach(var img in result.Images){using var stream=new MemoryStream(img);frames.Add(new Bitmap(stream));}
                picture.Source=frames[0];int i=0;
                timer.Interval=TimeSpan.FromMilliseconds(Math.Max(35,result.Interval));
                timer.Tick+=(_,_)=>picture.Source=frames[++i%frames.Count];timer.Start();
            }catch(Exception e){if(!cts.IsCancellationRequested)error.Text=Brief(e);}
        };
        try{await w.ShowDialog(this);}
        finally{editing=null;cts.Cancel();timer.Stop();picture.Source=null;frames.ForEach(x=>x.Dispose());Refresh();Pump();}
    }
}
