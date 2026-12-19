namespace Looplet;

public sealed partial class Home
{
    sealed class TelegramCode:Control
    {
        public bool[,]? Pixels {get;set;}
        public override void Render(DrawingContext context){
            if(Pixels is not {} code)return;
            int n=code.GetLength(0);
            double size=Math.Floor(Math.Min(Bounds.Width,Bounds.Height)/n);
            double origin=Math.Floor((Bounds.Width-size*n)/2);
            context.FillRectangle(Brushes.White,new Rect(Bounds.Size));
            for(int y=0;y<n;y++)
                for(int x=0;x<n;x++)
                    if(code[x,y])context.FillRectangle(Brushes.Black,new Rect(origin+x*size,origin+y*size,size,size));
        }
    }

    void AccountPage(ClassicWindow host,bool first){
        CancellationTokenSource? job=null;
        var qr=new TelegramCode{Width=244,Height=244,HorizontalAlignment=HorizontalAlignment.Left};
        var info=Label("",13,Text);
        var status=Label("",13,Green,true);
        var connect=Btn("",()=>{},true);
        var cancel=Btn("Отменить",()=>job?.Cancel());
        var back=Btn("< Назад",()=>ModelPage(this,true));
        var finish=Btn("",()=>{if(first)FinishSetup();else host.Close();},true);
        var target=Label("",13,Text,true);
        var publish=Btn("Выбрать чат или канал…",()=>{});
        var choices=Col(6);
        var extra=Col(7,Rule(),target,publish,choices);
        var passwordArea=Col(6);
        void Sync(){
            bool busy=job!=null;
            connect.Content=tdl.Connected?"Выйти из аккаунта":"Войти по QR-коду";
            finish.Content=first?(tdl.Connected?"Готово":"Пропустить и завершить"):"Закрыть";
            info.Text=tdl.Connected?"Нажмите «Из Telegram» в коллекции для импорта GIF. Для публикации выберите чат и нажмите «Отправить все» в коллекции.":
                $"Войдите через сторонний клиент tdl. Он получит доступ к аккаунту. {AppName} сможет загружать сохранённые GIF и отправлять их по вашей команде.";
            target.Text=db.Settings.Chat==0?"Чат для публикации не выбран":"Куда отправлять — "+db.Settings.Title+"  ·  "+db.Settings.Chat;
            connect.IsVisible=info.IsVisible=!busy;
            extra.IsVisible=!busy&&tdl.Connected;
            publish.IsVisible=choices.Children.Count==0;
            back.IsEnabled=finish.IsEnabled=!busy;
            cancel.IsVisible=busy;
            qr.Pixels=null;qr.IsVisible=false;passwordArea.Children.Clear();
        }
        Task<string> Password(){
            CheckLog("tdl password_prompt");
            var input=Field("Пароль двухэтапной проверки");
            input.PasswordChar='•';
            var answer=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Submit(){
                if(input.Text is not {Length:>0} value)return;
                input.Text="";passwordArea.Children.Clear();answer.TrySetResult(value);
            }
            qr.Pixels=null;qr.IsVisible=false;
            status.Text="Введите пароль двухэтапной проверки Telegram.";
            input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter)Submit();};
            passwordArea.Children.Add(Well(input));
            passwordArea.Children.Add(Btn("Продолжить",Submit,true));
            input.Focus();
            return answer.Task;
        }
        void Choose(Dialogs data){
            if(data.Chats.Length==0){status.Text="Не найдено доступных чатов. Проверьте права на публикацию.";return;}
            var chats=data.Chats.OrderBy(d=>d.Id>=0).ThenBy(d=>d.Title).ToArray();
            var find=Field("Поиск по названию или ID");
            var list=new ListBox{Height=154,BorderThickness=default,Background=Paint(White),ItemsSource=chats};
            find.TextChanged+=(_,_)=>list.ItemsSource=chats.Where(c=>c.ToString().Contains(find.Text??"",StringComparison.OrdinalIgnoreCase)).ToArray();
            choices.Children.Add(Well(find));
            choices.Children.Add(Well(list));
            choices.Children.Add(Row(8,Btn("Выбрать",()=>{
                if(list.SelectedItem is not Destination d){status.Text="Выберите чат из списка.";return;}
                try{db.Configure(db.Settings with{Account=data.Account,Chat=d.Id,Title=d.Title});}
                catch(IOException e){status.Text=Brief(e);return;}
                status.Text="Чат выбран. Сообщения не отправлялись.";
                choices.Children.Clear();Sync();Refresh();
            },true),Btn("Отмена",()=>{choices.Children.Clear();Sync();status.Text="";})));
            status.Text="Проверьте название и ID перед выбором.";
        }
        async Task Run(bool select=false){
            if(job!=null||closed)return;
            using var source=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
            choices.Children.Clear();job=source;Sync();status.Foreground=Paint(Green);
            void Update(string message)=>status.Text=message;
            try{
                if(select){
                    var data=await tdl.Chats(Update,source.Token);
                    source.Token.ThrowIfCancellationRequested();
                    Choose(data);
                }else if(tdl.Connected){
                    await tdl.Logout(Update,source.Token);
                    if(closed)return;
                    db.Configure(db.Settings with{Account=0,Chat=0,Title=""});
                    Update("Выполнен выход из аккаунта.");CheckLog("tdl logout");
                }else{
                    await tdl.Login(Update,pixels=>{
                        CheckLog("tdl qr_ready");
                        Update("На телефоне откройте Telegram → Настройки → Устройства → Подключить устройство и отсканируйте код.");
                        qr.Pixels=pixels;qr.IsVisible=true;qr.InvalidateVisual();
                    },Password,source.Token);
                    if(closed)return;
                    db.Configure(db.Settings with{Account=0,Chat=0,Title=""});
                    Update("Telegram подключён.");CheckLog("tdl connected");
                }
            }catch(OperationCanceledException){Update("Операция отменена.");}
            catch(Exception e){status.Foreground=Paint(Warn);Update(Brief(e));CheckLog("tdl account_failed "+e.GetType().Name);}
            finally{job=null;Sync();Refresh();}
        }
        connect.Click+=async (_,_)=>await Run();
        publish.Click+=async (_,_)=>await Run(true);
        Sync();
        var content=Col(8,Label("Импорт и публикация GIF",18,Text,true),info,status,qr,passwordArea,Row(6,connect,cancel),extra);
        host.Body=first?Page(2,content,back,finish):Page(0,content,finish);
        if(!first)host.Closing+=(_,e)=>{if(job!=null){e.Cancel=true;job.Cancel();}};
    }
}
