using System.Text.Json;
using System.Drawing;
using System.Windows.Forms;
namespace InjectionProduction;
public record Worker(string Name, decimal Percent);
public class Entry { public string Id {get;set;}=Guid.NewGuid().ToString(); public int Machine {get;set;} public DateTime Date {get;set;} public string Product {get;set;}=""; public string Shift {get;set;}="الأولى"; public decimal Produced {get;set;} public decimal Rejected {get;set;} public decimal Price {get;set;} public List<Worker> Workers {get;set;}=new(); public int Stage {get;set;} public string Notes {get;set;}=""; public string History {get;set;}=""; public string Payout {get;set;}=""; public decimal Value => (Produced-Rejected)*Price; }
public class Data { public decimal[] Prices {get;set;}=new decimal[5]; public List<Entry> Entries {get;set;}=new(); }
static class Program { [STAThread] static void Main(){ApplicationConfiguration.Initialize(); Application.Run(new MainForm());} }
// A navigation host with no native tab strip or hidden tab-header inset.
public sealed class PageHost : Panel {
 public sealed class Pages {
  readonly PageHost owner;
  internal Pages(PageHost owner){this.owner=owner;}
  public void Add(Panel page){owner.AddPage(page);}
 }
 public Pages TabPages {get;}
 readonly List<Panel> items=new();
 int selected=-1;
 public event EventHandler? SelectedIndexChanged;
 public PageHost(){TabPages=new Pages(this);}
 void AddPage(Panel page){
  items.Add(page); page.Dock=DockStyle.Fill;page.Margin=Padding.Empty;page.Visible=false;
  Controls.Add(page);if(selected<0)SelectedIndex=0;
 }
 public int SelectedIndex {get=>selected;set{
  if(value<0||value>=items.Count||value==selected)return;
  SuspendLayout();
  if(selected>=0)items[selected].Visible=false;
  selected=value;items[selected].Visible=true;items[selected].BringToFront();
  ResumeLayout(true);SelectedIndexChanged?.Invoke(this,EventArgs.Empty);
 }}
}
public class MainForm:Form {
 string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"InjectionProduction"); string file; Data data=new();
 string[] stages={"مسودة","أسطى الماكينة","مهندس الإنتاج","التكاليف","رئيس المرتبات","مدير الموارد البشرية","المراجعة الداخلية","معتمد نهائياً"};
 ComboBox shift=new(){DropDownStyle=ComboBoxStyle.DropDownList}; ComboBox machine=new(){DropDownStyle=ComboBoxStyle.DropDownList}; DateTimePicker date=new(){Format=DateTimePickerFormat.Short}; TextBox product=new(), notes=new(), workers=new(){Multiline=true,Height=75}, produced=new(), rejected=new(); DataGridView table=new(){ReadOnly=true,AllowUserToAddRows=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,Height=250,SelectionMode=DataGridViewSelectionMode.FullRowSelect}; Label summary=new(){AutoSize=true};
 public MainForm(){
 Directory.CreateDirectory(dir);file=Path.Combine(dir,"data.json");
 if(File.Exists(file)){try{data=JsonSerializer.Deserialize<Data>(File.ReadAllText(file))??new();}catch{MessageBox.Show("تعذر قراءة البيانات. احتفظ بنسخة من الملف قبل المتابعة.");Close();return;}}
 Text="إدارة إنتاج ماكينات الحقن"; Width=1250; Height=850; MinimumSize=new Size(900,650);
Text="الغـرابـاوي | إدارة إنتاج الحقن"; Width=1280; Height=850; MinimumSize=new Size(950,650); RightToLeft=RightToLeft.Yes; RightToLeftLayout=false; Font=new Font("Segoe UI",11); BackColor=Color.FromArgb(244,247,246); for(int i=1;i<=5;i++)machine.Items.Add(i); machine.SelectedIndex=0; shift.Items.AddRange(new object[]{"الأولى","الثانية","الثالثة"});shift.SelectedIndex=0; BuildShell(); RefreshGrid(); }
 Color green=Color.FromArgb(12,73,51), orange=Color.FromArgb(225,111,24);
 PageHost pages=new(){Dock=DockStyle.Fill,RightToLeft=RightToLeft.Yes};
 FlowLayoutPanel dashboard=new(){Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(20),RightToLeft=RightToLeft.No};
 PictureBox Logo(){var pic=new PictureBox{Width=110,Height=68,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.White}; var path=Path.Combine(AppContext.BaseDirectory,"logo.png"); if(File.Exists(path)){using var im=Image.FromFile(path);pic.Image=new Bitmap(im);}return pic;}
 Panel sidebar=new(){Dock=DockStyle.Right,Width=205,BackColor=Color.FromArgb(12,73,51),Padding=new Padding(10)};
 void BuildShell(){
 var header=new Panel{Dock=DockStyle.Top,Height=64,BackColor=Color.White,Padding=new Padding(12)};
 header.Controls.Add(new Label{Text="إدارة إنتاج ماكينات الحقن  |  EL GHARABAWY",ForeColor=green,Font=new Font("Segoe UI",16,FontStyle.Bold),Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleRight});

 // Explicit layout avoids RTL docking and overlapping navigation controls.
 var shell=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,RightToLeft=RightToLeft.No,Margin=Padding.Empty,Padding=Padding.Empty};
 shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,205));
 shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));
 shell.Controls.Add(pages,0,0);shell.Controls.Add(sidebar,1,0);sidebar.Dock=DockStyle.Fill;sidebar.Margin=Padding.Empty;pages.Margin=Padding.Empty;
 // Reserve header space explicitly; never rely on dock z-order under RTL.
 var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,RightToLeft=RightToLeft.No,Margin=Padding.Empty,Padding=Padding.Empty};
 root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
 root.RowStyles.Add(new RowStyle(SizeType.Absolute,64));
 root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
 header.Dock=DockStyle.Fill;header.Margin=Padding.Empty;shell.Margin=Padding.Empty;
 root.Controls.Add(header,0,0);root.Controls.Add(shell,0,1);Controls.Add(root);
 var logo=Logo();logo.Dock=DockStyle.Top;logo.Height=85;sidebar.Controls.Add(logo);
 var home=new Panel(){BackColor=BackColor};home.Controls.Add(dashboard);pages.TabPages.Add(home);
 var entry=new Panel(){BackColor=BackColor};pages.TabPages.Add(entry);
 var form=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(24)};entry.Controls.Add(form);
 form.Controls.Add(new Label{Text="تسجيل كشف إنتاج يومي",Font=new Font("Segoe UI",19,FontStyle.Bold),ForeColor=green,AutoSize=true});
 var row=new FlowLayoutPanel{Width=1050,Height=165,WrapContents=true};
 void Field(string name,Control c){var p=new Panel{Width=190,Height=75};p.Controls.Add(new Label{Text=name,Dock=DockStyle.Top,Height=30});c.Dock=DockStyle.Bottom;c.Height=34;p.Controls.Add(c);row.Controls.Add(p);}
 Field("الماكينة",machine);Field("التاريخ",date);Field("الوردية",shift);Field("المنتج",product);Field("الجوز المنتج",produced);Field("الجوز المرفوض",rejected);form.Controls.Add(row);
 form.Controls.Add(new Label{Text="العاملون: اسم العامل، النسبة (كل عامل في سطر) — مثال: أحمد,40",AutoSize=true});workers.Width=520;workers.Height=120;form.Controls.Add(workers);notes.Width=520;notes.PlaceholderText="ملاحظات";form.Controls.Add(notes);form.Controls.Add(Button("حفظ كشف جديد",Add));
 var list=new Panel(){BackColor=BackColor};pages.TabPages.Add(list);var lp=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(18)};list.Controls.Add(lp);lp.Controls.Add(summary);table.Width=1080;table.Height=330;lp.Controls.Add(table);
 var actions=new FlowLayoutPanel{Width=1100,Height=85};actions.Controls.Add(Button("اعتماد المرحلة التالية",Approve));actions.Controls.Add(Button("صرف للأسطى",Pay));actions.Controls.Add(Button("تأكيد التوزيع",ConfirmDistribution));actions.Controls.Add(Button("طباعة الإقرار والكشف",Print));lp.Controls.Add(actions);
 var settings=new Panel(){BackColor=BackColor};pages.TabPages.Add(settings);settings.Controls.Add(Button("تعديل أسعار الجوز",Prices));
 var weekly=new Panel(){BackColor=BackColor};pages.TabPages.Add(weekly);BuildWeek(weekly);
 var reports=new Panel(){BackColor=BackColor};pages.TabPages.Add(reports);var rp=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,Padding=new Padding(24)};reports.Controls.Add(rp);rp.Controls.Add(new Label{Text="تقارير الإنتاج للفترة المحددة",Font=new Font("Segoe UI",18,FontStyle.Bold),AutoSize=true,ForeColor=green});rp.Controls.Add(Button("تقرير حديث بالشعار — HTML / طباعة PDF",Report));rp.Controls.Add(Button("تصدير CSV",Export));
 var reportSummary=new Label{AutoSize=true,ForeColor=green,Font=new Font("Segoe UI",14,FontStyle.Bold)};
 var reportHint=new Label{AutoSize=true,ForeColor=Color.DimGray,Text="اختر الفترة من نافذة التقرير. يمكن حفظ التقرير PDF من نافذة الطباعة."};
 rp.Controls.Add(reportSummary);rp.Controls.Add(reportHint);
 var reportGrid=new DataGridView{Width=760,Height=260,ReadOnly=true,AllowUserToAddRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,BackgroundColor=Color.White};
 rp.Controls.Add(reportGrid);
 void refreshReports(){reportSummary.Text=$"إجمالي قيمة الإنتاج المسجل: {data.Entries.Sum(e=>e.Value):N2} جنيه | عدد الكشوف: {data.Entries.Count}";
 reportGrid.DataSource=null;reportGrid.DataSource=Enumerable.Range(1,5).Select(m=>new {الماكينة=m,عدد_الكشوف=data.Entries.Count(e=>e.Machine==m),الجوز_المقبول=data.Entries.Where(e=>e.Machine==m).Sum(e=>e.Produced-e.Rejected),القيمة=data.Entries.Where(e=>e.Machine==m).Sum(e=>e.Value)}).ToList();}
 reports.Enter+=(s,e)=>refreshReports();
 var nav=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(0,12,0,0)};
 sidebar.Controls.Add(nav);nav.BringToFront();logo.BringToFront();
 // Give the logo and navigation independent rows.
 sidebar.Controls.Clear();
 var navLayout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=Padding.Empty,Padding=Padding.Empty};
 navLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,90));navLayout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
 logo.Dock=DockStyle.Fill;logo.Margin=Padding.Empty;nav.Dock=DockStyle.Fill;nav.Margin=Padding.Empty;
 navLayout.Controls.Add(logo,0,0);navLayout.Controls.Add(nav,0,1);sidebar.Controls.Add(navLayout);
 var navButtons=new List<Button>();
 string[] names={"لوحة المتابعة","تسجيل الإنتاج","الكشوف والاعتمادات","إعدادات الماكينات","متابعة الأسبوع","التقارير"};
 for(int i=0;i<names.Length;i++){int index=i;var n=new Button{Text=names[i],Width=177,Height=44,FlatStyle=FlatStyle.Flat,ForeColor=Color.White,BackColor=green,TextAlign=ContentAlignment.MiddleRight,Cursor=Cursors.Hand};n.FlatAppearance.BorderSize=0;n.Click+=(s,e)=>pages.SelectedIndex=index;navButtons.Add(n);nav.Controls.Add(n);}
 void highlight(){for(int i=0;i<navButtons.Count;i++)navButtons[i].BackColor=i==pages.SelectedIndex?orange:green;}
 pages.SelectedIndexChanged+=(s,e)=>{highlight();if(pages.SelectedIndex==0)UpdateDashboard();};
 Shown+=(s,e)=>UpdateDashboard();
 var resizeTimer=new System.Windows.Forms.Timer{Interval=180};
 resizeTimer.Tick+=(s,e)=>{resizeTimer.Stop();if(pages.SelectedIndex==0)UpdateDashboard();};
 dashboard.SizeChanged+=(s,e)=>{if(pages.SelectedIndex==0 && dashboard.ClientSize.Width>100){resizeTimer.Stop();resizeTimer.Start();}};highlight();

 }
 void BuildWeek(Panel page){
 var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(18)};page.Controls.Add(panel);
 panel.Controls.Add(new Label{Text="متابعة الإنتاج اليومي خلال الأسبوع",Font=new Font("Segoe UI",20,FontStyle.Bold),ForeColor=green,AutoSize=true});
 var picker=new DateTimePicker{Format=DateTimePickerFormat.Short};panel.Controls.Add(new Label{Text="اختر أي تاريخ من الأسبوع",AutoSize=true});panel.Controls.Add(picker);
 var grid=new DataGridView{Width=1000,Height=270,ReadOnly=true,AllowUserToAddRows=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,RowHeadersVisible=false,RightToLeft=RightToLeft.Yes};
 var period=new Label{AutoSize=true,ForeColor=green};panel.Controls.Add(period);panel.Controls.Add(grid);
 DateTime start(){var d=picker.Value.Date;return d.AddDays(-(((int)d.DayOfWeek-(int)DayOfWeek.Wednesday+7)%7));}
 void refresh(){var d=start();period.Text=$"الأسبوع من {d:yyyy-MM-dd} إلى {d.AddDays(6):yyyy-MM-dd} | الصرف الخميس التالي";grid.Columns.Clear();grid.Rows.Clear();grid.Columns.Add("machine","الماكينة");for(int i=0;i<7;i++){var day=d.AddDays(i);grid.Columns.Add("d"+i,day.ToString("dd/MM"));}for(int m=1;m<=5;m++){int r=grid.Rows.Add();grid.Rows[r].Cells[0].Value="ماكينة "+m;for(int i=0;i<7;i++){var day=d.AddDays(i);var entries=data.Entries.Where(e=>e.Machine==m&&e.Date.Date==day).ToList();var cell=grid.Rows[r].Cells[i+1];cell.Value=entries.Count==0?"—":entries.Sum(e=>e.Produced-e.Rejected).ToString("N0");cell.Style.BackColor=entries.Count==0?Color.WhiteSmoke:Color.Honeydew;}}}
 picker.ValueChanged+=(s,e)=>refresh();panel.Controls.Add(Button("تسجيل إنتاج يومي",()=>{date.Value=picker.Value;pages.SelectedIndex=1;}));panel.Controls.Add(Button("تحديث المتابعة",refresh));page.Enter+=(s,e)=>refresh();refresh();
 }
 DateTime dashStart=DateTime.Today.AddDays(-(((int)DateTime.Today.DayOfWeek-(int)DayOfWeek.Wednesday+7)%7));
 DateTime dashEnd=DateTime.Today.AddDays(-(((int)DateTime.Today.DayOfWeek-(int)DayOfWeek.Wednesday+7)%7)+6);
 int dashMachine=0;
 void UpdateDashboard(){
 if(dashboard.IsDisposed || dashboard.ClientSize.Width < 100)return;
 dashboard.SuspendLayout();
 foreach(Control c in dashboard.Controls.Cast<Control>().ToArray())c.Dispose();
 dashboard.Controls.Clear();
 int width=Math.Max(360,dashboard.ClientSize.Width-55);
 var title=new Label{Text="نظرة عامة على الإنتاج",Font=new Font("Segoe UI",23,FontStyle.Bold),ForeColor=green,Width=width,Height=48,TextAlign=ContentAlignment.MiddleRight};dashboard.Controls.Add(title);
 var filter=new FlowLayoutPanel{Width=width,Height=48,WrapContents=false};
 var from=new DateTimePicker{Format=DateTimePickerFormat.Short,Value=dashStart,Width=120};var to=new DateTimePicker{Format=DateTimePickerFormat.Short,Value=dashEnd,Width=120};
 var mf=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=130};mf.Items.Add("كل الماكينات");for(int i=1;i<=5;i++)mf.Items.Add("ماكينة "+i);mf.SelectedIndex=dashMachine;
 filter.Controls.Add(new Label{Text="من",AutoSize=true});filter.Controls.Add(from);filter.Controls.Add(new Label{Text="إلى",AutoSize=true});filter.Controls.Add(to);filter.Controls.Add(mf);
 filter.Controls.Add(Button("تطبيق",()=>{if(to.Value.Date<from.Value.Date)throw new Exception("الفترة غير صحيحة");dashStart=from.Value.Date;dashEnd=to.Value.Date;dashMachine=mf.SelectedIndex;BeginInvoke(new Action(UpdateDashboard));}));dashboard.Controls.Add(filter);
 var entries=data.Entries.Where(e=>e.Date.Date>=dashStart&&e.Date.Date<=dashEnd&&(dashMachine==0||e.Machine==dashMachine)).ToList();
 void go(int page){pages.SelectedIndex=page;}
 var metrics=new FlowLayoutPanel{Width=width,Height=112,WrapContents=false,RightToLeft=RightToLeft.Yes};
 void metric(string caption,string value,int page,Color accent){int w=Math.Max(80,(width-32)/4);var card=new Panel{Width=w,Height=100,BackColor=Color.White,Padding=new Padding(12),Cursor=Cursors.Hand};var cap=new Label{Text=caption,Dock=DockStyle.Top,Height=27,ForeColor=Color.DimGray};var val=new Label{Text=value,Dock=DockStyle.Fill,Font=new Font("Segoe UI",19,FontStyle.Bold),ForeColor=accent};card.Controls.Add(val);card.Controls.Add(cap);card.Paint+=(s,e)=>{using var pen=new Pen(accent,3);e.Graphics.DrawLine(pen,0,0,card.Width,0);};card.Click+=(s,e)=>go(page);cap.Click+=(s,e)=>go(page);val.Click+=(s,e)=>go(page);metrics.Controls.Add(card);}
 metric("قيمة الإنتاج (جنيه)",entries.Sum(e=>e.Value).ToString("N2"),5,green);metric("الجوز المقبول",entries.Sum(e=>e.Produced-e.Rejected).ToString("N0"),4,green);metric("الكشوف",entries.Count.ToString(),2,Color.SteelBlue);metric("بانتظار الاعتماد",entries.Count(e=>e.Stage<7).ToString(),2,orange);dashboard.Controls.Add(metrics);
 var panels=new FlowLayoutPanel{Width=width,Height=282,WrapContents=false,RightToLeft=RightToLeft.Yes};
 int cw=Math.Max(150,(width-16)/2);
 var chart=new Panel{Width=cw,Height=270,BackColor=Color.White,Padding=new Padding(12)};chart.Controls.Add(new Label{Text="قيمة الإنتاج حسب الماكينة",Dock=DockStyle.Top,Height=35,Font=new Font("Segoe UI",13,FontStyle.Bold),ForeColor=green});
 var bars=new Panel{Dock=DockStyle.Fill};chart.Controls.Add(bars);bars.BringToFront();
 var totals=Enumerable.Range(1,5).Where(m=>dashMachine==0||m==dashMachine).Select(m=>(m,v:entries.Where(e=>e.Machine==m).Sum(e=>e.Value))).ToList();
 bars.Paint+=(s,e)=>{var g=e.Graphics;g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;decimal max=Math.Max(1,totals.Max(x=>x.v));int y=8;foreach(var t in totals){int w=Math.Max(0,(int)((bars.Width-145)*t.v/max));using var brush=new SolidBrush(green);using var track=new SolidBrush(Color.FromArgb(232,239,235));g.FillRectangle(track,10,y+19,Math.Max(1,bars.Width-20),10);if(w>0)g.FillRectangle(brush,10,y+19,w,10);g.DrawString($"ماكينة {t.m}  |  {t.v:N2}",Font,Brushes.DarkSlateGray,10,y);y+=43;}};
 bars.Cursor=Cursors.Hand;bars.Click+=(s,e)=>{dashMachine=0;go(4);};panels.Controls.Add(chart);
 var status=new Panel{Width=cw,Height=270,BackColor=Color.White,Padding=new Padding(12)};status.Controls.Add(new Label{Text="حالة الاعتمادات",Dock=DockStyle.Top,Height=35,Font=new Font("Segoe UI",13,FontStyle.Bold),ForeColor=green});
 var donut=new Panel{Dock=DockStyle.Fill,Cursor=Cursors.Hand};status.Controls.Add(donut);donut.BringToFront();int done=entries.Count(e=>e.Stage==7),pending=entries.Count-done;
 donut.Paint+=(s,e)=>{var g=e.Graphics;g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;int size=Math.Min(135,Math.Max(60,donut.Width/2));var rect=new Rectangle(12,20,size,size);using var bg=new Pen(Color.FromArgb(225,231,235),15);using var ok=new Pen(green,15);using var wait=new Pen(orange,15);g.DrawArc(bg,rect,0,360);if(entries.Count>0){g.DrawArc(ok,rect,-90,360f*done/entries.Count);g.DrawArc(wait,rect,-90+360f*done/entries.Count,360f*pending/entries.Count);}g.DrawString(entries.Count.ToString(),new Font("Segoe UI",18,FontStyle.Bold),Brushes.DarkSlateGray,rect.X+size/3,rect.Y+size/3);g.DrawString($"معتمد: {done}\nبانتظار الاعتماد: {pending}",Font,Brushes.DarkSlateGray,size+30,45);};donut.Click+=(s,e)=>go(2);panels.Controls.Add(status);dashboard.Controls.Add(panels);
 var recent=new Panel{Width=width,Height=245,BackColor=Color.White,Padding=new Padding(10)};recent.Controls.Add(new Label{Text="أحدث كشوف الإنتاج",Dock=DockStyle.Top,Height=32,Font=new Font("Segoe UI",13,FontStyle.Bold),ForeColor=green});var grid=new DataGridView{Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,BackgroundColor=Color.White};recent.Controls.Add(grid);grid.BringToFront();grid.DataSource=entries.OrderByDescending(e=>e.Date).Take(10).Select(e=>new {الماكينة=e.Machine,التاريخ=e.Date.ToString("yyyy-MM-dd"),المنتج=e.Product,القيمة=e.Value,المرحلة=stages[e.Stage]}).ToList();grid.CellDoubleClick+=(s,e)=>go(2);dashboard.Controls.Add(recent);
 dashboard.ResumeLayout();
 }
 void Report(){using var f=new Form{Text="فترة التقرير",Width=380,Height=240,RightToLeft=RightToLeft.Yes,RightToLeftLayout=true};var p=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown};f.Controls.Add(p);var start=new DateTimePicker();var end=new DateTimePicker();p.Controls.Add(new Label{Text="من تاريخ"});p.Controls.Add(start);p.Controls.Add(new Label{Text="إلى تاريخ"});p.Controls.Add(end);p.Controls.Add(Button("حفظ التقرير",()=>{if(end.Value.Date<start.Value.Date)throw new Exception("الفترة غير صحيحة");using var save=new SaveFileDialog{Filter="HTML|*.html",FileName="تقرير_الإنتاج.html"};if(save.ShowDialog()!=DialogResult.OK)return;var entries=data.Entries.Where(e=>e.Date.Date>=start.Value.Date&&e.Date.Date<=end.Value.Date).ToList();string esc(string x)=>System.Net.WebUtility.HtmlEncode(x);var logo=Path.Combine(AppContext.BaseDirectory,"logo.png");string img=File.Exists(logo)?"data:image/png;base64,"+Convert.ToBase64String(File.ReadAllBytes(logo)):"";var h=new System.Text.StringBuilder();h.Append("<!doctype html><html lang='ar' dir='rtl'><meta charset='utf-8'><style>body{font:16px 'Segoe UI',Arial;color:#183c30;margin:35px}header{border-bottom:4px solid #e16f18;display:flex;align-items:center;justify-content:space-between}img{width:130px}h1{color:#0c4933}table{width:100%;border-collapse:collapse;margin:18px 0}th{background:#0c4933;color:white}td,th{padding:10px;border:1px solid #cbd5d0}tr:nth-child(even){background:#f0f5f2}.total{font-size:22px;font-weight:bold} @media print{body{margin:10mm}thead{display:table-header-group}tr{break-inside:avoid}*{print-color-adjust:exact}}</style><header><img src='"+img+"'><h1>تقرير إنتاج ماكينات الحقن</h1></header>");h.Append($"<p>الفترة: {start.Value:yyyy-MM-dd} إلى {end.Value:yyyy-MM-dd}</p><p class='total'>إجمالي قيمة الإنتاج: {entries.Sum(e=>e.Value):N2} جنيه</p><table><thead><tr><th>الماكينة</th><th>التاريخ</th><th>المنتج</th><th>جوز مقبول</th><th>سعر الجوز</th><th>القيمة</th><th>المرحلة</th></tr></thead><tbody>");foreach(var e in entries)h.Append($"<tr><td>{e.Machine}</td><td>{e.Date:yyyy-MM-dd}</td><td>{esc(e.Product)}</td><td>{e.Produced-e.Rejected}</td><td>{e.Price:N2}</td><td>{e.Value:N2}</td><td>{stages[e.Stage]}</td></tr>");h.Append("</tbody></table><h2>تفصيل مستحقات العاملين</h2><table><thead><tr><th>الماكينة</th><th>التاريخ</th><th>العامل</th><th>النسبة</th><th>المستحق</th></tr></thead><tbody>");foreach(var e in entries)foreach(var w in e.Workers)h.Append($"<tr><td>{e.Machine}</td><td>{e.Date:yyyy-MM-dd}</td><td>{esc(w.Name)}</td><td>{w.Percent}%</td><td>{e.Value*w.Percent/100:N2}</td></tr>");h.Append("</tbody></table></html>");File.WriteAllText(save.FileName,h.ToString(),System.Text.Encoding.UTF8);f.Close();System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(save.FileName){UseShellExecute=true});}));f.ShowDialog();}
 Button Button(string title,Action action){var b=new Button{Text=title,AutoSize=true}; b.Click+=(s,e)=>{try{action();}catch(Exception ex){MessageBox.Show(ex.Message);}};return b;}
 void Save(){var tmp=file+".tmp";File.WriteAllText(tmp,JsonSerializer.Serialize(data,new JsonSerializerOptions{WriteIndented=true}));if(File.Exists(file))File.Copy(file,file+".bak",true);File.Move(tmp,file,true);RefreshGrid();}
 void Prices(){using var f=new Form{Text="أسعار الجوز",Width=360,Height=340,RightToLeft=RightToLeft.Yes,RightToLeftLayout=true};var p=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown};f.Controls.Add(p);var boxes=new List<TextBox>();for(int i=0;i<5;i++){p.Controls.Add(new Label{Text="سعر ماكينة "+(i+1),AutoSize=true});var t=new TextBox{Text=data.Prices[i].ToString()};boxes.Add(t);p.Controls.Add(t);}p.Controls.Add(Button("حفظ",()=>{var vals=boxes.Select(x=>decimal.Parse(x.Text)).ToArray();if(vals.Any(x=>x<=0))throw new Exception("السعر يجب أن يكون أكبر من صفر");data.Prices=vals;Save();f.Close();}));f.ShowDialog();}
 void Add(){int m=machine.SelectedIndex; decimal a=decimal.Parse(produced.Text),b=decimal.Parse(rejected.Text);if(a<0||b<0||b>a||data.Prices[m]<=0||string.IsNullOrWhiteSpace(product.Text))throw new Exception("راجع المنتج والكميات والسعر");var ws=workers.Lines.Where(x=>!string.IsNullOrWhiteSpace(x)).Select(x=>{var z=x.Split(',');if(z.Length!=2||string.IsNullOrWhiteSpace(z[0]))throw new Exception("صيغة العامل غير صحيحة");return new Worker(z[0].Trim(),decimal.Parse(z[1]));}).ToList();if(ws.Count==0||ws.Any(w=>w.Percent<=0)||ws.Sum(w=>w.Percent)!=100)throw new Exception("مجموع النسب يجب أن يساوي 100%");if(data.Entries.Any(e=>e.Machine==m+1&&e.Date.Date==date.Value.Date&&e.Shift==shift.Text&&e.Product==product.Text.Trim()))throw new Exception("يوجد كشف لهذا المنتج والماكينة والتاريخ بالفعل");data.Entries.Add(new Entry{Machine=m+1,Date=date.Value.Date,Shift=shift.Text,Product=product.Text.Trim(),Produced=a,Rejected=b,Price=data.Prices[m],Workers=ws,Notes=notes.Text});Save();}
 void RefreshGrid(){UpdateDashboard();table.DataSource=null;table.DataSource=data.Entries.Select(e=>new {الماكينة=e.Machine,التاريخ=e.Date.ToShortDateString(),الوردية=e.Shift,المنتج=e.Product,القيمة=e.Value,المرحلة=stages[e.Stage],الصرف=e.Payout}).ToList();summary.Text=$"إجمالي قيمة الكشوف: {data.Entries.Sum(e=>e.Value):N2} جنيه | عدد الكشوف: {data.Entries.Count}";}
 Entry Selected(){if(table.CurrentRow==null)throw new Exception("اختر كشفاً");return data.Entries[table.CurrentRow.Index];}
 void Approve(){var e=Selected();if(e.Stage>=7)return;if(MessageBox.Show("تأكيد الانتقال من "+stages[e.Stage]+"؟","اعتماد تجريبي",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;e.Stage++;e.History+=DateTime.Now+" : "+stages[e.Stage]+"\n";Save();}
 void Pay(){var e=Selected();if(e.Stage!=7||e.Payout!="")throw new Exception("يلزم الاعتماد النهائي وعدم الصرف سابقاً");if(MessageBox.Show("تسجيل تسليم المبلغ للأسطى؟ لا تسجل إلا بعد الاستلام الفعلي.","صرف",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;e.Payout="صرف للأسطى - بانتظار إثبات التوزيع";Save();}
 void ConfirmDistribution(){var e=Selected();if(e.Payout!="صرف للأسطى - بانتظار إثبات التوزيع")throw new Exception("يلزم تسجيل الصرف للأسطى أولاً");using var f=new OpenFileDialog{Title="اختر كشف التوزيع الموقع",Filter="PDF or images|*.pdf;*.jpg;*.jpeg;*.png"};if(f.ShowDialog()!=DialogResult.OK)return;if(MessageBox.Show("هل راجعت كشف التوزيع الموقع وتأكدت من استلام العاملين؟","تأكيد التوزيع",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;var folder=Path.Combine(dir,"attachments");Directory.CreateDirectory(folder);var target=Path.Combine(folder,e.Id+Path.GetExtension(f.FileName));File.Copy(f.FileName,target,true);e.History+=DateTime.Now+" : إثبات توزيع "+target+"\n";e.Payout="تم تأكيد التوزيع";Save();}
 void Export(){using var f=new Form{Text="فترة التقرير",Width=360,Height=220,RightToLeft=RightToLeft.Yes,RightToLeftLayout=true};var p=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown};f.Controls.Add(p);var start=new DateTimePicker();var end=new DateTimePicker();p.Controls.Add(new Label{Text="من"});p.Controls.Add(start);p.Controls.Add(new Label{Text="إلى"});p.Controls.Add(end);p.Controls.Add(Button("تصدير",()=>{if(end.Value.Date<start.Value.Date)throw new Exception("الفترة غير صحيحة");using var s=new SaveFileDialog{Filter="CSV|*.csv"};if(s.ShowDialog()!=DialogResult.OK)return;var lines=new List<string>{"الماكينة,التاريخ,المنتج,السعر,القيمة,المرحلة"};foreach(var e in data.Entries.Where(e=>e.Date.Date>=start.Value.Date&&e.Date.Date<=end.Value.Date))lines.Add($"{e.Machine},{e.Date:yyyy-MM-dd},\"{e.Product.Replace("\"","\"\"")}\",{e.Price},{e.Value},{stages[e.Stage]}");File.WriteAllLines(s.FileName,lines,new System.Text.UTF8Encoding(true));f.Close();}));f.ShowDialog();}
 void Print(){var e=Selected();using var doc=new System.Drawing.Printing.PrintDocument();int page=0;doc.BeginPrint+=(s,p)=>page=0;doc.PrintPage+=(s,p)=>{var lines=new List<string>{"إقرار استلام ومسؤولية توزيع مستحقات الإنتاج",$"الماكينة: {e.Machine}  التاريخ: {e.Date:yyyy-MM-dd}",$"إجمالي المبلغ: {e.Value:N2} جنيه","أقر أنا / .................... باستلام المبلغ لتوزيعه على العاملين بالكشف","طبقاً للمبالغ المعتمدة، وأتحمل مسؤولية التوزيع وإعادة المتبقي","وتقديم كشف موقع من العاملين بما يفيد الاستلام.","توقيع الأسطى: ............  مسؤول الصرف: ............","كشف التوزيع"};lines.AddRange(e.Workers.Select(w=>$"{w.Name} | {w.Percent}% | {e.Value*w.Percent/100:N2} | توقيع ........"));using var font=new Font("Segoe UI",11);float y=p.MarginBounds.Top;while(page<lines.Count && y+40<=p.MarginBounds.Bottom){p.Graphics!.DrawString(lines[page++],font,Brushes.Black,new RectangleF(p.MarginBounds.Left,y,p.MarginBounds.Width,40),new StringFormat{Alignment=StringAlignment.Far,FormatFlags=StringFormatFlags.DirectionRightToLeft});y+=40;}p.HasMorePages=page<lines.Count;};using var preview=new PrintPreviewDialog{Document=doc};preview.ShowDialog();}
}
