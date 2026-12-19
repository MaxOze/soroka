namespace Looplet;

public sealed partial class Home
{
    async Task Setup(){
        if(!unlocked||configuring)return;
        configuring=true;
        var dialog=Dialog("Модель и компоненты",710,620);
        ModelPage(dialog,false);
        try{await dialog.ShowDialog(this);}
        finally{configuring=false;Refresh();Pump();}
    }
    static Control Page(int step,Control content,params Control[] actions){
        var viewport=new ScrollViewer{Content=content,Margin=new Thickness(10,6,6,10)};
        Control top=viewport;
        if(step!=0){
            var brand=Label(AppName,30,White,true);
            brand.Margin=new Thickness(14,12,0,0);
            var legend=Col(8,Label("Шаг "+step+" из 2",13,"#80ffff",true),
                Label(step==1?"Выбор компонентов":"Подключение Telegram",14,White,true));
            legend.Margin=new Thickness(14,4,8,18);
            var banner=Well(GridOf("*","Auto,*,Auto",brand,new WizardArt(),legend),Blue);
            banner.Margin=new Thickness(0,0,10,10);
            top=GridOf("207,*","*",banner,viewport);
        }
        var buttons=Row(7,actions);
        buttons.HorizontalAlignment=HorizontalAlignment.Right;
        buttons.Margin=new Thickness(0,10,0,0);
        foreach(var b in actions)b.MinWidth=96;
        return Box(GridOf("*","*,Auto,Auto",top,Rule(),buttons),PanelBg,10);
    }

    void PromptPage(ClassicWindow host,bool first,Action back){
        var input=Field("Укажите, как описывать GIF",Models.EffectivePrompt(db.Settings.Prompt),true);
        input.Height=260;
        ScrollViewer.SetVerticalScrollBarVisibility(input,ScrollBarVisibility.Auto);
        var error=Label("",13,Warn);
        var reset=Btn("По умолчанию",()=>{
            input.Text=Models.DefaultPrompt;
            input.CaretIndex=0;
            input.Focus();
        });
        var save=Btn("Сохранить",()=>{
            if(string.IsNullOrWhiteSpace(input.Text))return;
            var prompt=input.Text.Trim().ReplaceLineEndings("\n");
            try{db.Configure(db.Settings with{Prompt=prompt==Models.DefaultPrompt.ReplaceLineEndings("\n")?"":prompt});}
            catch(IOException e){error.Text=Brief(e);return;}
            back();
        },true);
        input.TextChanged+=(_,_)=>{
            save.IsEnabled=!string.IsNullOrWhiteSpace(input.Text);
            error.Text=save.IsEnabled?"":"Введите промпт или верните текст по умолчанию.";
        };
        var content=Col(10,Label("Промпт для описания GIF",18,Text,true),
            Label("Общий для всех моделей. Изменения применятся при следующем анализе. Готовые подписи сохранятся.",13,Text),
            Well(input),Label("Модель возвращает описание и теги на двух языках. Поля ответа — en, ru, tagsEn и tagsRu."),
            error);
        host.Body=Page(first?1:0,content,reset,save,Btn("Отмена",back));
        input.Focus();
    }

    void ModelPage(ClassicWindow host,bool first){
        Choice? selected=Choice.Models.FirstOrDefault(x=>x.Id==db.Settings.Model)
            ??(media.Installed&&db.Settings.Model==""?null:Choice.Models[2]);
        var info=Label("",13,Green,true);
        var picks=Col(0);
        var sample=Label("",13,Text);
        HashSet<string>? installed=null;
        var inventory=Label("Проверяю установленные модели…",12);
        var prompt=Btn("Промпт...",()=>{});
        var details=Label("",13,Text);
        var test=Btn("Проверить на одной GIF...",()=>{});
        var install=Btn("Установить",()=>{});
        var next=Btn(first?"Далее >":"Закрыть",()=>{
            if(!first){host.Close();return;}
            if(media.Installed&&db.Settings.Model==(selected?.Id??""))AccountPage(this,true);
        },true);
        CancellationTokenSource? job=null;
        var cancel=Btn("Отменить",()=>job?.Cancel());
        var blocks=Enumerable.Range(0,24).Select(_=>new Border{Background=Paint(Blue),Margin=new Thickness(1,0)}).ToArray();
        var meter=new UniformGrid{Rows=1,Columns=blocks.Length,Height=13};
        foreach(var block in blocks)meter.Children.Add(block);
        var loading=Well(meter,PanelBg,1);
        int tick=0;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(90)};
        timer.Tick+=(_,_)=>{
            for(int i=0;i<blocks.Length;i++)blocks[i].Opacity=(tick-i+blocks.Length)%blocks.Length<6?1:0;
            tick=(tick+1)%blocks.Length;
        };
        void Sync(){
            bool busy=job!=null;
            bool available=selected!=null&&installed?.Contains(selected.Id)==true;
            bool current=media.Installed&&db.Settings.Model==(selected?.Id??"")&&(selected==null||installed==null||available);
            next.IsEnabled=!busy&&(!first||current);
            prompt.IsEnabled=!busy;
            test.IsEnabled=!busy&&current&&selected!=null;
            picks.IsEnabled=!busy;
            install.IsEnabled=!busy&&!current;
            install.Content=selected==null?(media.Installed?"Выбрать ручной режим":"Установить FFmpeg"):
                current?"Выбрана":available?(media.Installed?"Выбрать":"Установить FFmpeg"):"Установить и выбрать";
            cancel.IsVisible=loading.IsVisible=busy;
            if(busy)timer.Start();else timer.Stop();
            details.Text=selected==null
                ?"Для просмотра и ручной разметки нужен только FFmpeg (около 31 МБ). Модель можно добавить позже в настройках."
                :"Кадры обрабатываются на компьютере. Кроме модели могут понадобиться FFmpeg (около 31 МБ) и Ollama (около 1,8 ГБ).";
        }
        void DrawModels(){
            picks.Children.Clear();
            foreach(Choice? model in Choice.Models.Cast<Choice?>().Append(null)){
                bool active=model==selected;
                var b=Btn("",()=>{
                    selected=model;sample.Text=info.Text="";DrawModels();
                });
                b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.HorizontalAlignment=HorizontalAlignment.Stretch;
                b.Classes.Add("flat");if(active)b.Classes.Add("selected");
                b.Background=Paint(active?Blue:White);
                b.Padding=new Thickness(9,5);
                var color=active?White:Text;
                var name=(model?.Name??"Ручная разметка")+(model==Choice.Models[2]?"  (рекомендуется)":"");
                bool available=model!=null&&installed?.Contains(model.Id)==true;
                var size=Line(model?.Size??"—",13,color);
                size.HorizontalAlignment=HorizontalAlignment.Right;
                b.Content=GridOf("26,*,Auto","Auto",new PixelArt(active?"checked":"radio"),
                    Col(2,Label(name,13,color,true),Label(model?.Advice??"Без модели, описания и теги вводятся вручную",12,active?White:Muted)),
                    available?Col(2,Line("Установлена",12,active?White:Green,true),size):size);
                picks.Children.Add(b);
            }
            Sync();
        }
        DrawModels();
        async Task CheckModels(){
            using var probe=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
            void StopProbe(object? sender,EventArgs e)=>probe.Cancel();
            host.Closed+=StopProbe;
            try{
                var found=await models.Installed(probe.Token);
                if(probe.IsCancellationRequested)return;
                installed=found;
                inventory.IsVisible=found==null;
                inventory.Text=found==null?"Не удалось проверить список моделей Ollama.":"";
                DrawModels();
            }catch(OperationCanceledException) when(probe.IsCancellationRequested){}
            finally{host.Closed-=StopProbe;}
        }
        var checking=CheckModels();
        async Task Run(Func<CancellationToken,Task> action){
            if(job!=null||closed)return;
            using var source=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
            job=source;
            sample.Text="";info.Foreground=Paint(Green);Sync();
            try{await action(source.Token);}
            catch(Exception e){info.Foreground=Paint(Warn);info.Text=Brief(e);}
            finally{job=null;Sync();}
        }
        install.Click+=async (_,_)=>await Run(async ct=>{
            info.Text="Проверяю компоненты...";
            await media.Install(s=>info.Text="FFmpeg — "+s,ct);
            if(selected!=null){
                await checking.WaitAsync(ct);
                await models.Install(selected,s=>info.Text=s,ct);
                ct.ThrowIfCancellationRequested();
                (installed??=new(StringComparer.OrdinalIgnoreCase)).Add(selected.Id);
                inventory.IsVisible=false;
                DrawModels();
            }
            ct.ThrowIfCancellationRequested();
            db.Configure(db.Settings with{Model=selected?.Id??""});
            info.Text=selected==null?"Ручной режим готов.":"Выбрана модель "+selected.Name+".";
            Refresh(true);
        });
        test.Click+=async (_,_)=>{
            if(selected==null||db.Settings.Model!=selected.Id)return;
            if(db.Items.Values.Any(x=>x.State==Stage.Working)){info.Text="Дождитесь окончания текущего анализа.";return;}
            await Run(async ct=>{
                var pick=await host.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{
                    Title="Пробный анализ без добавления в коллекцию",AllowMultiple=false,
                    FileTypeFilter=[new FilePickerFileType("GIF и MP4"){Patterns=["*.gif","*.mp4"]}]
                });
                ct.ThrowIfCancellationRequested();
                if(pick.Count==0||pick[0].TryGetLocalPath() is not string path)return;
                info.Text="Проверяю "+selected.Name+"...";
                var watch=Stopwatch.StartNew();
                await models.Start(ct);
                var clip=new Clip("test",Path.GetFileName(path),path,DateTime.UtcNow,new Post());
                var post=await Analyze(clip,selected.Id,ct);
                info.Text=$"{selected.Name}  ·  {watch.Elapsed.TotalSeconds:F1} с  ·  без публикации";
                sample.Text=post.Caption();
            });
        };
        var ram=GC.GetGCMemoryInfo().TotalAvailableMemoryBytes/1073741824d;
        var content=Col(9,
            Label(first?"Как вы хотите описывать GIF?":"Модель и компоненты",18,Text,true),
            Label($"Выберите локальную модель или ручную разметку. Доступно около {ram:F0} ГБ оперативной памяти. Требования к памяти указаны ориентировочно.",13,Text),
            Well(picks),inventory,details,Row(6,install,test,prompt,cancel),loading,info,sample);
        var page=Page(first?1:0,content,next);
        prompt.Click+=(_,_)=>PromptPage(host,first,()=>{
            host.Body=page;
            sample.Text="";
            prompt.Focus();
        });
        host.Body=page;
        if(!first)host.Closing+=(_,e)=>{if(job!=null){e.Cancel=true;job.Cancel();}};
    }
    async Task Account(){
        if(!unlocked)return;
        if(importing||sending){Note("Завершите импорт или отправку перед сменой канала.");return;}
        var dialog=Dialog("Telegram",610,568);
        AccountPage(dialog,false);
        await dialog.ShowDialog(this);Refresh();
    }
}
