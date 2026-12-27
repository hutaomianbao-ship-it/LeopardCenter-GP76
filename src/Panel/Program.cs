using System.Text.Json;
using System.Reflection;
using System.Diagnostics;

namespace Leopard;

internal class Preferences
{
    public int Seconds {get;set;}=2;
    public bool ToTray {get;set;}=true;
public bool AutoHardware {get;set;}=true;
    public bool Hotkey {get;set;}
    public bool RestoreOnWake {get;set;}
    public string? Light {get;set;}
    public string? Curve {get;set;}
    public bool LightTheme {get;set;}
    public static Preferences Load()
    {
        try
        {
            var options=JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Program.Config),Program.Json)??new();
            if(options.Seconds is not (1 or 2 or 3 or 5))options.Seconds=2;
            return options;
        }catch{return new();}
    }
    public void Save()
    {
        var tmp=Program.Config+".tmp";
        File.WriteAllText(tmp,JsonSerializer.Serialize(this,Program.Json));
        File.Move(tmp,Program.Config,true);
    }
}

internal static class Program
{
    public static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    public static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LeopardCenter");
    public static string Config=>Path.Combine(Root,"preferences.json");
    public static void Log(string action)
    {
        try
        {
            string file=Path.Combine(Root,"activity.log");
            if(File.Exists(file) && new FileInfo(file).Length>150000) File.Move(file,file+".1",true);
            File.AppendAllText(file,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"  "+action.Replace('\n',' ')+"\n");
        }catch{}
    }
    public static Stream Resource(string path)=>Assembly.GetExecutingAssembly().GetManifestResourceStream(path)??throw new FileNotFoundException(path);
    [STAThread]
    public static void Main(string[] args)
    {
        Directory.CreateDirectory(Root);
        ApplicationConfiguration.Initialize();
        if(args is ["--diagnose"])
        {
            try
            {
                using var monitor=new MonitorHub();
                monitor.Inspect();monitor.Read();Thread.Sleep(1600);
                File.WriteAllText(Path.Combine(Root,"diagnostics.json"),JsonSerializer.Serialize(new{monitor.Device,monitor.Plans,data=monitor.Read(),screen=Screen.PrimaryScreen?.Bounds.ToString()},Json));
            }
            catch(Exception ex){Log(ex.ToString());Environment.ExitCode=1;}
            return;
        }
        bool review=args.Contains("--review");
        using var unique=new Mutex(true,@"Local\Leopard.GP76."+ (review?"QA":"Panel"),out bool primary);
        using var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Leopard.GP76.Show"+(review?".QA":""));
        if(!primary){show.Set();return;}
        try
        {
            Application.ThreadException+=(_,e)=>Log("UI "+e.Exception);
            using var window=new MainWindow(args);
            var listener=ThreadPool.RegisterWaitForSingleObject(show,(_,_)=>{try{window.BeginInvoke(window.Reveal);}catch{}},null,-1,false);
            Application.Run(window);
            listener.Unregister(null);
        }
        catch(Exception ex){Log(ex.ToString());MessageBox.Show("启动失败。"+ex.Message+"\n\n日志保存在 "+Root,"Leopard Center");}
    }
}
