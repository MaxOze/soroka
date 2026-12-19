namespace Looplet;

public sealed partial class Home:ClassicWindow
{
    readonly Library db;
    readonly MediaTools media;
    readonly Models models;
    readonly CancellationTokenSource life=new();
    readonly TextBox search=Field("Поиск по описанию, тегам и имени файла");
    readonly StackPanel filters=Col(0);
    readonly TextBlock notice=Line("Перетащите GIF или MP4 в окно",13,Muted);
    readonly TextBlock destination=Line("Канал не выбран",13,Blue);
    readonly TextBlock modelName=Line("",13,Text,true);
    readonly TextBlock heading=Line("Все гифки",13,White,true);
    readonly TextBlock counter=Line("",13,Muted);
    readonly TextBlock progress=Line("",13,Muted);
    readonly ScrollViewer scroll=new(){HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    readonly Button send,pause,back,forward;
    readonly List<Bitmap> posters=[];
    Stage? filter;
    int page;
    const int PerPage=24;
    bool processing,sending,importing,closed,configuring;
    CancellationTokenSource images=new();
    CancellationTokenSource? operation;
    string[] visible=[];
    readonly Dictionary<string,TextBlock> states=new(),captions=new(),tags=new();
    readonly Control collection;
    bool unlocked;
    readonly Tdl tdl;
    readonly bool diagnostics=Environment.GetEnvironmentVariable("LOOPLET_DIAGNOSTICS")=="1";
    void CheckLog(string status){
        if(!diagnostics)return;
        try{File.AppendAllText(Path.Combine(".build","tdl-check.log"),$"{DateTime.UtcNow:O} desktop {status}\n");}
        catch(IOException){}catch(UnauthorizedAccessException){}
    }
    public Home(Library library):base(true){
        tdl=new(library,CheckLog);
        db=library;media=new(db.Root);models=new(db.Root,s=>new ZstdSharp.DecompressionStream(s));
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        bool first=!db.Settings.CanOpen(media.Installed);
        if(diagnostics)Opened+=(_,_)=>CheckLog(first?"setup":"opened");
        Width=first?888:1110;Height=first?602:734;MinWidth=800;MinHeight=500;
        Button Tool(string icon,string caption,Action action){
            var b=Btn("",action);b.Content=Row(6,new PixelArt(icon),Line(caption));
            return b;
        }
        send=Btn("Отправить",()=>_=Publish(),true);
        pause=Btn("Пауза",()=>{
            db.Configure(db.Settings with{Paused=!db.Settings.Paused});Refresh();Pump();
        });
        back=Btn("<",()=>{page--;Refresh(true);});
        forward=Btn(">",()=>{page++;Refresh(true);});
        var tools=Row(4,Tool("folder","Добавить файлы...",()=>_=Pick()),
            Tool("telegram","Из Telegram",()=>_=ImportSaved()),pause,
            Tool("stop","Стоп",()=>operation?.Cancel()),send);
        var settings=Tool("setup","Настройки...",()=>_=Setup());
        var toolbar=GridOf("*,Auto","Auto",tools,settings);
        var account=Tool("telegram","Telegram...",()=>_=Account());
        account.HorizontalAlignment=HorizontalAlignment.Stretch;
        var sidebar=GridOf("*","Auto,*,Auto",
            Box(Row(5,new PixelArt("folder"),Line("Коллекция",13,Text,true)),PanelBg,5),
            Well(new ScrollViewer{Content=filters}),
            Col(6,new Border{Height=2},Line("Модель"),Strip(modelName),Line("Канал"),Strip(destination),account));
        var title=Box(Row(5,new PixelArt("film"),heading),Blue,4);
        var find=GridOf("Auto,*","Auto",Line("Поиск  "),Well(search));
        find.Margin=new Thickness(0,0,0,6);
        var main=GridOf("*","Auto,Auto,*",find,title,Well(scroll,"#808080"));
        main.Margin=new Thickness(7,0,0,0);
        var footer=GridOf("*,Auto,Auto","*",Strip(notice),Strip(progress),Row(5,new Border{Width=2},back,counter,forward));
        var area=GridOf("187,*","*",sidebar,main);
        area.Margin=new Thickness(0,7);
        collection=Box(GridOf("*","Auto,Auto,*,Auto",toolbar,new Border{Child=Rule(),Margin=new Thickness(0,6,0,0)},area,footer),PanelBg,4);
        scroll.SizeChanged+=(_,e)=>{if(scroll.Content is Grid workspace)workspace.MinHeight=e.NewSize.Height;};
        search.TextChanged+=(_,_)=>{page=0;Refresh(true);};
        DragDrop.SetAllowDrop(collection,true);
        collection.AddHandler(DragDrop.DragOverEvent,(_,e)=>{e.DragEffects=unlocked&&e.DataTransfer.Contains(DataFormat.File)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;});
        collection.AddHandler(DragDrop.DropEvent,(_,e)=>{
            if(!unlocked)return;
            var files=e.DataTransfer.TryGetFiles()?.OfType<IStorageFile>().Select(x=>x.TryGetLocalPath()).OfType<string>().ToArray();
            if(files!=null)_=ImportFiles(files);e.Handled=true;
        });
        if(first){
            if(db.Settings.Onboarded)db.Configure(db.Settings with{Onboarded=false});
            Title=AppName+" — Мастер настройки";
            ModelPage(this,true);
        }else{
            ShowCollection();
            Opened+=(_,_)=>Pump();
        }
        Closed+=(_,_)=>{
            closed=true;unlocked=false;life.Cancel();operation?.Cancel();images.Cancel();
            scroll.Content=null;
            foreach(var poster in posters)poster.Dispose();
            models.Dispose();db.Dispose();
        };
    }
    void ShowCollection(){
        Title=AppName+" — Коллекция GIF";
        Body=collection;
        unlocked=true;
        Refresh(true);
    }
    void FinishSetup(){
        if(closed||unlocked)return;
        if(!media.Installed){ModelPage(this,true);return;}
        db.Configure(db.Settings with{Onboarded=true});
        ShowCollection();
        Pump();
    }
    void Note(string message,bool error=false){
        notice.Text=message;notice.Foreground=Paint(error?Warn:Muted);ToolTip.SetTip(notice,message);
    }
    void Refresh(bool reset=false){
        if(!unlocked)return;
        var all=db.Items.Values;
        int ready=all.Count(x=>x.State==Stage.Ready);
        send.Content=sending?"Отправка...":$"Отправить все ({ready})";
        send.IsEnabled=!sending && !importing && ready>0;
        pause.Content=Row(5,new PixelArt(db.Settings.Paused?"send":"pause"),Line(db.Settings.Paused?"Продолжить":"Пауза"));
        destination.Text=!tdl.Connected||db.Settings.Chat==0?"Канал не выбран":db.Settings.Title;
        modelName.Text=Choice.Models.FirstOrDefault(x=>x.Id==db.Settings.Model)?.Name??"Ручная разметка";
        progress.Text=(db.Settings.Paused?"Пауза после текущей GIF":"В очереди   "+all.Count(x=>x.State==Stage.Waiting))+"     /     "+(tdl.Connected?"Telegram подключён":"Telegram отключён");
        filters.Children.Clear();
        foreach(Stage? s in new Stage?[]{null,Stage.Waiting,Stage.Working,Stage.Ready,Stage.Sending,Stage.Sent,Stage.Error,Stage.Check}){
            int count=s==null?all.Count:all.Count(c=>c.State==s);
            if(count==0 && s is Stage.Sending or Stage.Check && filter!=s)continue;
            string name=s==null?"Все гифки":Status(s.Value);
            var active=s==filter;
            var b=Btn(name,()=>{filter=s;page=0;Refresh(true);});
            b.Classes.Add("flat");if(active)b.Classes.Add("selected");
            b.Padding=new Thickness(6,4);b.Background=Paint(active?Blue:White);
            b.HorizontalAlignment=HorizontalAlignment.Stretch;b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            b.Content=GridOf("*,Auto","Auto",Row(6,new PixelArt(s==null?"folder":"film"),Line(name,13,active?White:Text)),Line(count.ToString(),13,active?White:Muted));
            filters.Children.Add(b);
        }
        var result=all.Where(c=>(filter==null||c.State==filter)&&c.Matches(search.Text??"")).OrderByDescending(x=>x.Added).ToArray();
        int pages=Math.Max(1,(result.Length+PerPage-1)/PerPage);
        page=Math.Clamp(page,0,pages-1);back.IsEnabled=page>0;forward.IsEnabled=page+1<pages;
        counter.Text=$"{page+1} / {pages}";heading.Text=(filter==null?"Все гифки":Status(filter.Value))+"  ("+result.Length+")";
        var clips=result.Skip(page*PerPage).Take(PerPage).ToArray();
        if(reset)scroll.Offset=default;
        if(!reset&&clips.Select(x=>x.Hash).SequenceEqual(visible)&&visible.Length>0){
            foreach(var c in clips)UpdateCard(c);
            return;
        }
        images.Cancel();images=new();
        visible=clips.Select(x=>x.Hash).ToArray();
        states.Clear();captions.Clear();tags.Clear();
        scroll.Content=null;foreach(var image in posters)image.Dispose();posters.Clear();
        if(clips.Length==0){
            var empty=Col(12,Magpie.ImageAt(64),Label(all.Count==0?"Перетащите сюда GIF или MP4":"Здесь пока пусто",16,Text,true),
                Label(all.Count==0?"Можно добавить сразу несколько файлов или забрать сохранённые GIF из Telegram.":"Смените фильтр или уточните запрос."),
                Btn(all.Count==0?"Выбрать файлы":"Показать все",()=>{if(all.Count==0)_=Pick();else{filter=null;search.Text="";Refresh(true);}},true));
            empty.MaxWidth=370;empty.HorizontalAlignment=HorizontalAlignment.Center;empty.VerticalAlignment=VerticalAlignment.Center;
            var panel=new Rim(White,Black,new Rim("#dfdfdf",Shadow,Box(empty,PanelBg,22)));
            panel.Margin=new Thickness(12);panel.HorizontalAlignment=HorizontalAlignment.Center;panel.VerticalAlignment=VerticalAlignment.Center;
            var workspace=new Grid{Background=Paint("#008080"),Children={panel}};
            workspace.MinHeight=Math.Max(0,scroll.Bounds.Height);
            scroll.Content=workspace;return;
        }
        // Reflow existing controls without reloading posters or resetting the page.
        static int Columns(double width)=>Math.Max(1,(int)Math.Round(width/220));
        var cards=new UniformGrid{Columns=Columns(scroll.Bounds.Width),VerticalAlignment=VerticalAlignment.Top};
        cards.SizeChanged+=(_,e)=>cards.Columns=Columns(e.NewSize.Width);
        foreach(var clip in clips){
            var id=clip.Hash;
            var image=new Image{Stretch=Stretch.Uniform,Height=142};
            var frame=Well(image,Black);frame.ClipToBounds=true;
            states[id]=Line("",12,Muted,true);captions[id]=Line("",14,Text,true);tags[id]=Line("",12,Muted);
            UpdateCard(clip);
            var card=Btn("",()=>_=Edit(db.Items[id]));
            card.Background=Paint(PanelBg);card.HorizontalContentAlignment=HorizontalAlignment.Stretch;card.HorizontalAlignment=HorizontalAlignment.Stretch;
            card.Margin=new Thickness(4);card.Padding=new Thickness(6);
            card.Content=Col(7,frame,states[id],captions[id],tags[id]);
            cards.Children.Add(card);_=LoadPoster(clip,image,images.Token);
        }
        scroll.Content=cards;
    }
    void UpdateCard(Clip c){
        states[c.Hash].Text=Status(c.State);states[c.Hash].Foreground=Paint(Tone(c.State));
        captions[c.Hash].Text=c.Post.Ru.Length>0?c.Post.Ru:c.Name;
        tags[c.Hash].Text=c.Issue.Length>0?c.Issue:c.Post.RuTags.Length==0?"Открыть карточку":string.Join("  ",Post.Tags(c.Post.RuTags).Select(x=>"#"+x));
    }
    async Task LoadPoster(Clip c,Image image,CancellationToken ct){
        try{
            var path=await media.Poster(c,ct);
            ct.ThrowIfCancellationRequested();
            var bmp=new Bitmap(path);posters.Add(bmp);image.Source=bmp;
            CheckLog("preview_ok");
        }catch(Exception e){if(!ct.IsCancellationRequested){CheckLog("preview_failed");ToolTip.SetTip(image,Brief(e));}}
    }
}
