using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Xml;
using System.Xml.Serialization;
using Microsoft.Win32;

[assembly: AssemblyTitle("FrameShift Free")]
[assembly: AssemblyProduct("FrameShift Tweaks")]
[assembly: AssemblyDescription("Optional Windows settings management with verified restore and per-setting backups")]
[assembly: AssemblyCompany("FrameShift Tweaks")]
[assembly: AssemblyVersion("0.3.1.0")]
[assembly: AssemblyFileVersion("0.3.1.0")]

namespace FrameShift {
    public sealed class BackupRow {
        public string Id { get; set; }
        public string Before { get; set; }
        public string After { get; set; }
    }
    public sealed class Backup {
        public string UserSid { get; set; }
        public List<BackupRow> Changes { get; set; }
        public Backup() { Changes = new List<BackupRow>(); }
    }
    internal sealed class Setting {
        public string Id, Label, Detail;
        public Func<string> Read;
        public Func<string,string> Desired;
        public Action<string> Write;
        public override string ToString() { return Label + "  —  " + Detail; }
    }
    internal static class Native {
        [DllImport("user32.dll", SetLastError=true)]
        private static extern bool SystemParametersInfoW(uint action,uint param,IntPtr data,uint flags);
        [DllImport("powrprof.dll")]
        private static extern uint PowerGetActiveScheme(IntPtr root,out IntPtr scheme);
        [DllImport("powrprof.dll")]
        private static extern uint PowerSetActiveScheme(IntPtr root,ref Guid scheme);
        [DllImport("powrprof.dll")]
        private static extern uint PowerEnumerate(IntPtr root,IntPtr scheme,IntPtr subgroup,uint access,uint index,byte[] buffer,ref uint size);
        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);
        private const uint SendUpdate = 3; // SPIF_UPDATEINIFILE | SPIF_SENDCHANGE
        internal static int[] ReadSpi(uint action,int count,bool sized) {
            IntPtr p=Marshal.AllocHGlobal(count*4);
            try {
                for(int i=0;i<count;i++) Marshal.WriteInt32(p,i*4,0);
                if(sized) Marshal.WriteInt32(p,count*4);
                if(!SystemParametersInfoW(action,sized?(uint)(count*4):0,p,0)) throw new Win32Exception();
                int[] values=new int[count]; Marshal.Copy(p,values,0,count); return values;
            } finally { Marshal.FreeHGlobal(p); }
        }
        internal static void WriteSpi(uint action,int[] values,bool sized) {
            IntPtr p=Marshal.AllocHGlobal(values.Length*4);
            try {
                Marshal.Copy(values,0,p,values.Length);
                if(!SystemParametersInfoW(action,sized?(uint)(values.Length*4):0,p,SendUpdate)) throw new Win32Exception();
            } finally { Marshal.FreeHGlobal(p); }
        }
        internal static void WriteBoolean(uint action,string value) {
            if(value!="0" && value!="1") throw new InvalidDataException("Invalid Boolean");
            if(!SystemParametersInfoW(action,0,new IntPtr(value=="1"?1:0),SendUpdate)) throw new Win32Exception();
        }
        internal static string ActivePower() {
            IntPtr p;
            uint result=PowerGetActiveScheme(IntPtr.Zero,out p);
            if(result!=0) throw new Win32Exception((int)result);
            if(p==IntPtr.Zero) throw new InvalidOperationException("No active plan");
            try { return ((Guid)Marshal.PtrToStructure(p,typeof(Guid))).ToString("D"); }
            finally { LocalFree(p); }
        }
        internal static bool HasPower(Guid plan) {
            for(uint i=0;i<128;i++) {
                uint size=16; byte[] value=new byte[16];
                uint result=PowerEnumerate(IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,16,i,value,ref size);
                if(result==259) return false;
                if(result!=0) throw new Win32Exception((int)result);
                if(size==16 && new Guid(value)==plan) return true;
            }
            throw new InvalidOperationException("Unexpected power plan enumeration");
        }
        internal static void SetPower(string value) {
            Guid plan;
            if(!Guid.TryParse(value,out plan) || !HasPower(plan)) throw new InvalidOperationException("Power plan unavailable");
            uint result=PowerSetActiveScheme(IntPtr.Zero,ref plan);
            if(result!=0) throw new Win32Exception((int)result);
        }
    }
    internal static class Settings {
        private const string GameBar=@"Software\Microsoft\GameBar";
        private const string GameCapture=@"Software\Microsoft\Windows\CurrentVersion\GameDVR";
        private const string GameDvr=@"System\GameConfigStore";
        private const string Layers=@"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
        private static readonly Guid High=new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
        internal static bool Same(string a,string b) { return string.Equals(a,b,StringComparison.Ordinal); }
        internal static string Numbers(int[] a) { return string.Join(",", a.Select(n=>n.ToString(CultureInfo.InvariantCulture)).ToArray()); }
        internal static int[] ParseNumbers(string s,int length) {
            if(s==null || s.Length>128) throw new InvalidDataException("Invalid backup value");
            string[] parts=s.Split(',');
            if(parts.Length!=length) throw new InvalidDataException("Invalid backup value");
            int[] values=new int[length];
            for(int i=0;i<length;i++) if(!int.TryParse(parts[i],NumberStyles.Integer,CultureInfo.InvariantCulture,out values[i]))
                throw new InvalidDataException("Invalid backup number");
            return values;
        }
        // Validate the entire journal without reading or changing operating-system settings.
        // This catches corrupted/forged targets before any rollback attempt, including power.
        internal static void ValidateBackup(BackupRow row) {
            if(row==null || string.IsNullOrEmpty(row.Id) || row.Id.Length>1030 || Same(row.Before,row.After))
                throw new InvalidDataException("Invalid saved setting");
            Setting setting=Find(row.Id);
            if(row.Id=="power") {
                Guid original;
                if(!Guid.TryParseExact(row.Before,"D",out original) || original==Guid.Empty ||
                    !Same(row.Before,original.ToString("D")) || !Same(row.After,High.ToString("D")))
                    throw new InvalidDataException("Invalid saved power plan");
                return;
            }
            if(row.Id.StartsWith("game:",StringComparison.Ordinal)) {
                if((row.Before!=null && (row.Before.Length>4096 || row.Before.IndexOf('\0')>=0)) ||
                    row.After==null || row.After.Length>4140 || row.After.IndexOf('\0')>=0)
                    throw new InvalidDataException("Invalid compatibility backup");
            } else if(row.Id=="mouse") {
                int[] v=ParseNumbers(row.Before,3);
                if(v[0]<0 || v[1]<0 || v[2]<0 || v[2]>2 || !Same(row.Before,Numbers(v)))
                    throw new InvalidDataException("Invalid mouse backup");
            } else if(row.Id=="sticky" || row.Id=="filter") {
                int flags;
                if(!int.TryParse(row.Before,NumberStyles.None,CultureInfo.InvariantCulture,out flags) ||
                    (flags&~12)!=0 || !Same(row.Before,flags.ToString(CultureInfo.InvariantCulture)))
                    throw new InvalidDataException("Invalid accessibility backup");
            } else if(row.Before!="0" && row.Before!="1") {
                throw new InvalidDataException("Invalid Boolean backup");
            }
            if(!Same(setting.Desired(row.Before),row.After)) throw new InvalidDataException("Unexpected saved target");
        }
        private static void CheckCapturePolicy() {
            using(RegistryKey k=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\GameDVR")) {
                if(k!=null && k.GetValue("AllowGameDVR",null)!=null) throw new InvalidOperationException("Managed by Windows policy");
            }
        }
        private static Setting RegistryToggle(string id,string label,string detail,string path,string name,string target,bool capture) {
            Func<string> read=delegate {
                if(capture) CheckCapturePolicy();
                using(RegistryKey key=Registry.CurrentUser.OpenSubKey(path)) {
                    if(key==null) throw new InvalidOperationException("Setting unavailable");
                    object v=key.GetValue(name,null);
                    if(!(v is int) || key.GetValueKind(name)!=RegistryValueKind.DWord || ((int)v!=0 && (int)v!=1))
                        throw new InvalidOperationException("Setting unavailable");
                    return ((int)v).ToString(CultureInfo.InvariantCulture);
                }
            };
            return new Setting { Id=id, Label=label, Detail=detail, Read=read, Desired=old=>target,
                Write=delegate(string v) {
                    if(v!="0" && v!="1") throw new InvalidDataException("Invalid registry Boolean");
                    read();
                    using(RegistryKey key=Registry.CurrentUser.OpenSubKey(path,true)) {
                        if(key==null) throw new InvalidOperationException("Setting unavailable");
                        key.SetValue(name,int.Parse(v,CultureInfo.InvariantCulture),RegistryValueKind.DWord);
                    }
                }
            };
        }
        private static Setting BoolEffect(string id,string label,uint get,uint set) {
            return new Setting {Id=id,Label=label,Detail="Optional visual preference",
                Read=()=>Native.ReadSpi(get,1,false)[0]==0?"0":"1", Desired=old=>"0",
                Write=v=>Native.WriteBoolean(set,v)};
        }
        // Only the hotkey and confirmation bits are changed. Preserve all accessibility behaviour.
        private static Setting Hotkey(string id,string label,uint get,uint set,int count) {
            const int mask=12;
            Func<string> read=delegate {
                int flags=Native.ReadSpi(get,count,true)[1];
                if((flags&1)!=0) throw new InvalidOperationException("Accessibility feature active; preserving it");
                return (flags&mask).ToString(CultureInfo.InvariantCulture);
            };
            return new Setting {Id=id,Label=label,Detail="Disable optional keyboard shortcut prompt; never disable active accessibility",
                Read=read,Desired=old=>"0",Write=delegate(string v) {
                    int desired=int.Parse(v,CultureInfo.InvariantCulture);
                    if((desired&~mask)!=0) throw new InvalidDataException("Invalid accessibility flags");
                    int[] values=Native.ReadSpi(get,count,true);
                    if((values[1]&1)!=0) throw new InvalidOperationException("Accessibility feature active");
                    values[1]=(values[1]&~mask)|desired;
                    Native.WriteSpi(set,values,true);
                }};
        }
        internal static List<Setting> Base() {
            var list=new List<Setting> {
                RegistryToggle("mode","Game Mode","Enable when supported",GameBar,"AutoGameModeEnabled","1",false),
                RegistryToggle("allowmode","Game Mode support","Enable when supported",GameBar,"AllowAutoGameMode","1",false),
                new Setting { Id="mouse",Label="Mouse acceleration",Detail="Changes pointer sensitivity; optional",
                    Read=()=>Numbers(Native.ReadSpi(3,3,false)),
                    Desired=old=>{int[] v=ParseNumbers(old,3);v[2]=0;return Numbers(v);},
                    Write=v=>{int[] a=ParseNumbers(v,3);if(a[2]<0 || a[2]>2) throw new InvalidDataException("Invalid mouse setting");Native.WriteSpi(4,a,false);}},
                Hotkey("sticky","Sticky Keys shortcut",0x3a,0x3b,2),
                Hotkey("filter","Filter Keys shortcut",0x32,0x33,6),
                new Setting { Id="power", Label="High Performance power plan",Detail="Plugged-in PCs only; may increase heat and power use",
                    Read=()=>Native.ActivePower(),
                    Desired=old=>{if(SystemInformation.PowerStatus.PowerLineStatus!=PowerLineStatus.Online) throw new InvalidOperationException("AC power not confirmed");
                        if(!Native.HasPower(High)) throw new InvalidOperationException("High Performance unavailable");return High.ToString("D");},
                    Write=v=>Native.SetPower(v)},
                RegistryToggle("bar","Game Bar controller shortcut","May change controller shortcut",GameBar,"UseNexusForGameBarEnabled","0",false),
                RegistryToggle("capture","Game recording (capture)","Turns off supported capture setting",GameCapture,"AppCaptureEnabled","0",true),
                RegistryToggle("dvr","Game DVR","Turns off supported recording setting",GameDvr,"GameDVR_Enabled","0",true),
                new Setting { Id="anim",Label="Window animations",Detail="Optional visual preference",
                    Read=()=>Native.ReadSpi(0x48,2,true)[1]==0?"0":"1", Desired=old=>"0",
                    Write=v=>{if(v!="0" && v!="1") throw new InvalidDataException("Invalid animation setting");Native.WriteSpi(0x49,new int[]{8,int.Parse(v,CultureInfo.InvariantCulture)},true);}},
                BoolEffect("menu","Menu animations",0x1002,0x1003),
                BoolEffect("combo","Combo box animations",0x1004,0x1005),
                BoolEffect("list","List smooth scrolling",0x1006,0x1007),
                BoolEffect("selection","Selection fade",0x1014,0x1015),
                BoolEffect("tooltip","Tooltip animations",0x1016,0x1017),
                BoolEffect("shadow","Drop shadows",0x1024,0x1025),
                BoolEffect("cursor","Cursor shadow",0x101a,0x101b),
                BoolEffect("client","Client-area animations",0x1042,0x1043)
            };
            return list;
        }
        private static bool SafeGamePath(string path) {
            if(string.IsNullOrWhiteSpace(path) || path.Length>1024 || !Path.IsPathRooted(path)) return false;
            try {
                if(path.Length<4 || path[1]!=':' || path[2]!='\\' || path.Substring(2).IndexOf(':')>=0 ||
                    path.IndexOfAny(Path.GetInvalidPathChars())>=0 ||
                    !string.Equals(Path.GetFullPath(path),path,StringComparison.OrdinalIgnoreCase)) return false;
                string name=Path.GetFileName(path);
                return new[]{"FortniteClient-Win64-Shipping.exe","VALORANT-Win64-Shipping.exe","RobloxPlayerBeta.exe"}.Contains(name,StringComparer.OrdinalIgnoreCase)
                    && path.Length>=3 && path[1]==':' && path[2]=='\\';
            } catch { return false; }
        }
        internal static Setting Game(string path) {
            if(!SafeGamePath(path)) throw new InvalidDataException("Unrecognised game path");
            Func<string> read=delegate {
                using(RegistryKey k=Registry.CurrentUser.OpenSubKey(Layers)) {
                    if(k==null) throw new InvalidOperationException("Compatibility settings unavailable");
                    object value=k.GetValue(path,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if(value==null) return null;
                    if(!(value is string) || k.GetValueKind(path)!=RegistryValueKind.String) throw new InvalidDataException("Unexpected compatibility setting");
                    return (string)value;
                }
            };
            return new Setting { Id="game:"+path,Label=Path.GetFileNameWithoutExtension(path)+" fullscreen option",
                Detail="Optional Windows compatibility flag; does not modify game files",
                Read=read,
                Desired=old=>{const string token="DISABLEDXMAXIMIZEDWINDOWEDMODE";if((old??"").Split(' ').Contains(token,StringComparer.OrdinalIgnoreCase))return old;return string.IsNullOrWhiteSpace(old)?"~ "+token:old.TrimEnd()+" "+token;},
                Write=delegate(string v) {
                    read();
                    using(RegistryKey k=Registry.CurrentUser.OpenSubKey(Layers,true)) {
                        if(k==null) throw new InvalidOperationException("Compatibility settings unavailable");
                        if(v==null) k.DeleteValue(path,false);else k.SetValue(path,v,RegistryValueKind.String);
                    }
                }};
        }
        internal static IEnumerable<Setting> FindGames() {
            var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(DriveInfo drive in DriveInfo.GetDrives()) {
                try { if(drive.IsReady && drive.DriveType==DriveType.Fixed) {
                    paths.Add(Path.Combine(drive.RootDirectory.FullName,@"Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe"));
                    paths.Add(Path.Combine(drive.RootDirectory.FullName,@"Program Files\Epic Games\Fortnite\FortniteGame\Binaries\Win64\FortniteClient-Win64-Shipping.exe"));
                }} catch {}
            }
            try {
                string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),@"Epic\EpicGamesLauncher\Data\Manifests");
                if(Directory.Exists(root)) foreach(string file in Directory.GetFiles(root,"*.item")) {
                    try {
                        if(new FileInfo(file).Length>2000000) continue;
                        var manifest=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(file));
                        object name,display,location;
                        bool fortnite=(manifest.TryGetValue("AppName",out name)&& Convert.ToString(name)=="Fortnite") ||
                            (manifest.TryGetValue("DisplayName",out display)&& Convert.ToString(display)=="Fortnite");
                        if(fortnite && manifest.TryGetValue("InstallLocation",out location) && location is string)
                            paths.Add(Path.Combine((string)location,@"FortniteGame\Binaries\Win64\FortniteClient-Win64-Shipping.exe"));
                    } catch {}
                }
            } catch {}
            try {
                string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Roblox\Versions");
                if(Directory.Exists(root)) foreach(string version in Directory.GetDirectories(root))
                    paths.Add(Path.Combine(version,"RobloxPlayerBeta.exe"));
            } catch {}
            foreach(string path in paths) if(SafeGamePath(path) && File.Exists(path)) yield return Game(path);
        }
        internal static Setting Find(string id) {
            if(id==null) throw new InvalidDataException("Missing setting ID");
            if(id.StartsWith("game:",StringComparison.Ordinal)) return Game(id.Substring(5));
            Setting s=Base().FirstOrDefault(a=>a.Id==id);
            if(s==null) throw new InvalidDataException("Unknown setting ID");
            return s;
        }
    }
    internal sealed class RestorePoint {
        public string Description;
        public uint Sequence;
        public DateTime Created;
    }
    internal static class Recovery {
        internal static List<RestorePoint> Recent() {
            var result=new List<RestorePoint>();
            using(var c=new ManagementClass(new ManagementScope(@"root\default"),new ManagementPath("SystemRestore"),null))
            using(var rows=c.GetInstances()) {
                foreach(ManagementObject row in rows) using(row) {
                    try {
                        var p=new RestorePoint {Description=Convert.ToString(row["Description"]),Sequence=Convert.ToUInt32(row["SequenceNumber"]),
                            Created=ManagementDateTimeConverter.ToDateTime(Convert.ToString(row["CreationTime"])).ToUniversalTime()};
                        double age=(DateTime.UtcNow-p.Created).TotalHours;
                        if(p.Sequence!=0 && !string.IsNullOrWhiteSpace(p.Description) && Convert.ToUInt32(row["RestorePointType"])!=13 && age>=0 && age<24) result.Add(p);
                    }catch {}
                }
            }
            return result.OrderByDescending(p=>p.Created).ThenByDescending(p=>p.Sequence).ToList();
        }
        internal static bool Same(RestorePoint a,RestorePoint b) {
            return a.Sequence==b.Sequence && a.Description==b.Description && a.Created==b.Created;
        }
        internal static bool VerifyOrCreate(IWin32Window owner,Action<string> log) {
            try {
                var points=Recent();
                if(points.Count==0) {
                    string label="FrameShift-Free-"+Guid.NewGuid().ToString("N").Substring(0,10);
                    DateTime start=DateTime.UtcNow.AddSeconds(-2);
                    log("Requesting a Windows restore point…");
                    using(var c=new ManagementClass(new ManagementScope(@"root\default"),new ManagementPath("SystemRestore"),null))
                    using(var input=c.GetMethodParameters("CreateRestorePoint")) {
                        input["Description"]=label; input["RestorePointType"]=(uint)12; input["EventType"]=(uint)100;
                        using(var output=c.InvokeMethod("CreateRestorePoint",input,null)) {
                            uint result=Convert.ToUInt32(output["ReturnValue"]);
                            if(result!=0) throw new InvalidOperationException("System Restore returned "+result);
                        }
                    }
                    points=Recent();
                    var created=points.FirstOrDefault(p=>p.Description==label && p.Created>=start);
                    if(created!=null) {log("Verified new restore point #"+created.Sequence);return true;}
                }
                if(points.Count==0) throw new InvalidOperationException("No verified recent restore point");
                RestorePoint point=points[0];
                if(MessageBox.Show(owner,"Use the existing Windows restore point from "+point.Created.ToLocalTime().ToString("g")+"?\n\nFrameShift will also save exact setting backups. System Restore can undo unrelated system changes.","Verify recovery",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) {
                    log("Cancelled. No settings changed.");return false;
                }
                if(!Recent().Any(p=>Same(p,point))) throw new InvalidOperationException("Restore point no longer available");
                log("Verified existing restore point #"+point.Sequence);return true;
            } catch(Exception e) {
                log("STOPPED: "+e.Message+". No new tweaks applied.");
                MessageBox.Show(owner,"No verified restore point. Open Create a restore point in Windows, enable protection if needed, create a point and try again. No new tweaks were applied.","Recovery required",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                return false;
            }
        }
    }
    internal sealed class Journal : IDisposable {
        private readonly string file,sid;
        private readonly FileStream mutex;
        internal Backup Data;
        internal Journal() : this(null) {}
        internal Journal(string isolatedTestDirectory) {
            sid=WindowsIdentity.GetCurrent().User.Value;
            string directory=isolatedTestDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FrameShift-Store");
            Directory.CreateDirectory(directory);
            RejectReparse(directory);
            file=Path.Combine(directory,"rollback.xml");
            RejectReparse(file);RejectReparse(file+".previous");
            if(!File.Exists(file) && File.Exists(file+".previous"))
                throw new InvalidDataException("The main recovery journal is missing. Preserve the previous journal and seek recovery assistance.");
            RejectReparse(Path.Combine(directory,"session.lock"));
            mutex=new FileStream(Path.Combine(directory,"session.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            try {
                Data=new Backup{UserSid=sid};
                if(File.Exists(file)) {
                    if(new FileInfo(file).Length>2000000) throw new InvalidDataException("Backup too large; manual recovery required");
                    var settings=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=2000000};
                    using(var reader=XmlReader.Create(file,settings)) Data=(Backup)new XmlSerializer(typeof(Backup)).Deserialize(reader);
                    if(Data==null || Data.UserSid!=sid || Data.Changes==null || Data.Changes.Count>200 || Data.Changes.Any(r=>r==null||r.Id==null) ||
                       Data.Changes.Select(r=>r.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Data.Changes.Count)
                        throw new InvalidDataException("Backup invalid or belongs to another Windows account");
                    foreach(BackupRow row in Data.Changes) Settings.ValidateBackup(row);
                }
            }catch {mutex.Dispose();throw;}
        }
        private static void RejectReparse(string path) {
            if((File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("Recovery path cannot be a symbolic link or junction");
        }
        internal void Save() {
            // A unique CreateNew file avoids following an existing temporary-file link.
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            RejectReparse(Path.GetDirectoryName(file));
            RejectReparse(file);RejectReparse(file+".previous");
            try {
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    new XmlSerializer(typeof(Backup)).Serialize(stream,Data);stream.Flush(true);
                }
                if(File.Exists(file)) File.Replace(temp,file,file+".previous");else File.Move(temp,file);
            } finally { if(File.Exists(temp)) File.Delete(temp); }
        }
        internal void Add(BackupRow row) {
            Settings.ValidateBackup(row);
            if(Data.Changes.Count>=200 || Data.Changes.Any(r=>string.Equals(r.Id,row.Id,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Duplicate or excessive saved settings");
            Data.Changes.Add(row);
            try{Save();}catch{Data.Changes.RemoveAt(Data.Changes.Count-1);throw;}
        }
        internal void Remove(BackupRow row) {
            int at=Data.Changes.IndexOf(row);Data.Changes.RemoveAt(at);
            try{Save();}catch{Data.Changes.Insert(at,row);throw;}
        }
        public void Dispose() {mutex.Dispose();}
    }
    internal sealed class MainForm : Form {
        private readonly Journal journal;
        private readonly CheckedListBox choices;
        private readonly TextBox log;
        private readonly Button scan,apply,revert,settings;
        private readonly Label status;
        private readonly Color background=Color.FromArgb(18,13,29), panel=Color.FromArgb(31,23,48), purple=Color.FromArgb(135,60,235);
        private List<Setting> available=new List<Setting>();
        internal MainForm(Journal j) {
            journal=j; Text="FrameShift Free | 0.3.1 open-source beta"; Font=new Font("Segoe UI",10); BackColor=background; ForeColor=Color.White;
            AutoScaleMode=AutoScaleMode.Font;
            Size=new Size(960,780); MinimumSize=new Size(580,540); StartPosition=FormStartPosition.CenterScreen;
            var root=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=7,Padding=new Padding(26),BackColor=background};
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,55));root.RowStyles.Add(new RowStyle(SizeType.Absolute,48));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,48));root.RowStyles.Add(new RowStyle(SizeType.Absolute,34));
            root.RowStyles.Add(new RowStyle(SizeType.Percent,58));root.RowStyles.Add(new RowStyle(SizeType.Absolute,32));root.RowStyles.Add(new RowStyle(SizeType.Percent,42));
            var heading=new Label {Text="FrameShift / Free",Font=new Font("Segoe UI",26,FontStyle.Bold),ForeColor=Color.White,Dock=DockStyle.Fill};
            root.Controls.Add(heading,0,0);
            root.Controls.Add(new Label {Text="Review optional Windows settings before applying. A verified restore point and exact backups are required. No FPS or latency guarantees.",Dock=DockStyle.Fill,ForeColor=Color.FromArgb(206,197,224)},0,1);
            var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=true,Padding=new Padding(0)};
            scan=MakeButton("Scan settings",150,panel);apply=MakeButton("Optimise selected",170,purple);revert=MakeButton("Revert all",130,panel);settings=MakeButton("Windows settings",160,panel);
            buttons.Controls.AddRange(new Control[]{scan,apply,revert,settings});root.Controls.Add(buttons,0,2);
            buttons.SizeChanged+=delegate {
                int width=buttons.Controls.Cast<Control>().Sum(c=>c.Width+c.Margin.Horizontal);
                int height=buttons.Controls.Cast<Control>().Max(c=>c.Height+c.Margin.Vertical);
                int rows=1,used=0;
                foreach(Control button in buttons.Controls) {
                    int w=button.Width+button.Margin.Horizontal;
                    if(used>0 && used+w>buttons.ClientSize.Width){rows++;used=0;}
                    used+=w;
                }
                int target=width<=buttons.ClientSize.Width?height+9:height*rows+12;
                if(root.RowStyles[2].Height!=target) root.RowStyles[2].Height=target;
            };
            status=new Label{Text="Scan to review changes",Dock=DockStyle.Fill,ForeColor=Color.FromArgb(194,160,255),Font=new Font("Segoe UI",11,FontStyle.Bold)};
            root.Controls.Add(status,0,3);
            choices=new CheckedListBox {Dock=DockStyle.Fill,CheckOnClick=true,BackColor=panel,ForeColor=Color.White,BorderStyle=BorderStyle.FixedSingle,HorizontalScrollbar=true};
            root.Controls.Add(choices,0,4);
            root.Controls.Add(new Label{Text="Activity and recovery",Dock=DockStyle.Fill,Font=new Font("Segoe UI",11,FontStyle.Bold),ForeColor=Color.White},0,5);
            log=new TextBox {Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,BackColor=panel,ForeColor=Color.White,BorderStyle=BorderStyle.FixedSingle,Font=new Font("Consolas",10)};
            root.Controls.Add(log,0,6);Controls.Add(root);
            scan.Click+=delegate{Busy(Scan);};apply.Click+=delegate{Busy(Apply);};revert.Click+=delegate{Busy(Revert);};
            settings.Click+=delegate{try{Process.Start(new ProcessStartInfo("ms-settings:gaming-gamebar"){UseShellExecute=true});}catch(Exception e){Log(e.Message);}};
            FormClosing+=delegate(object sender,FormClosingEventArgs e) {
                if(journal.Data.Changes.Count>0 && e.CloseReason==CloseReason.UserClosing)
                    MessageBox.Show(this,"You have saved changes. Use Revert all before uninstalling FrameShift. Backups remain in your local FrameShift-Store folder.","Saved settings",MessageBoxButtons.OK,MessageBoxIcon.Information);
            };
            Log("Open-source beta — check the release signature; performance is not benchmarked. Does not modify game files, request network access, or disable security protections.");
            Log("Saved changes: "+journal.Data.Changes.Count);Log("Scan first; select only settings you want to change.");
        }
        private Button MakeButton(string text,int width,Color color) {
            return new Button{Text=text,Width=width,Height=39,FlatStyle=FlatStyle.Flat,BackColor=color,ForeColor=Color.White,Margin=new Padding(0,0,8,0)};
        }
        private void Log(string text) { log.AppendText(text+Environment.NewLine);log.SelectionStart=log.TextLength;log.ScrollToCaret();log.Refresh(); }
        private void Busy(Action action) {
            scan.Enabled=apply.Enabled=revert.Enabled=settings.Enabled=false;choices.Enabled=false;
            try{action();}catch(Exception e){Log("STOPPED: "+e.Message);}
            finally{scan.Enabled=apply.Enabled=revert.Enabled=settings.Enabled=true;choices.Enabled=true;status.Text="Available: "+available.Count+"   |   Saved changes: "+journal.Data.Changes.Count;}
        }
        private void Scan() {
            choices.Items.Clear();available.Clear();
            var all=Settings.Base();all.AddRange(Settings.FindGames());
            foreach(Setting s in all) {
                try {
                    if(journal.Data.Changes.Any(r=>string.Equals(r.Id,s.Id,StringComparison.OrdinalIgnoreCase))){Log("SAVED: "+s.Label+" (revert first)");continue;}
                    string old=s.Read(),next=s.Desired(old);
                    if(Settings.Same(old,next)){Log("ALREADY SET: "+s.Label);continue;}
                    available.Add(s);choices.Items.Add(s,false);Log("AVAILABLE: "+s.Label);
                }catch(Exception e){Log("SKIP: "+s.Label+" — "+e.Message);}
            }
            if(available.Count==0) Log("No supported changes needed.");
        }
        private void Apply() {
            var selected=choices.CheckedItems.Cast<Setting>().ToList();
            if(selected.Count==0){Log("Select at least one available setting.");return;}
            if(journal.Data.Changes.Count>0){Log("Revert existing saved changes before starting another optimisation.");return;}
            // Legacy beta used a different journal. Never overwrite or consume it.
            string prior=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"FrameShift-Free\backup-v1.json");
            if(File.Exists(prior)) {
                try {
                    if(new FileInfo(prior).Length>2000000) throw new InvalidDataException("Legacy backup too large");
                    string content=File.ReadAllText(prior).Trim();
                    object parsed=new JavaScriptSerializer().DeserializeObject(content);
                    if(!(parsed is object[]) || ((object[])parsed).Length!=0) {
                        Log("Legacy FrameShift rollback data detected. Resolve the earlier backup with developer guidance or Windows System Restore before starting new optimisations. Do not run a flagged binary.");return;
                    }
                } catch(Exception e) {Log("Cannot verify the legacy backup: "+e.Message);return;}
            }
            var pending=new List<BackupRow>();
            foreach(Setting s in selected) {
                try {
                    string old=s.Read(),next=s.Desired(old);
                    if(!Settings.Same(old,next)) {
                        var row=new BackupRow{Id=s.Id,Before=old,After=next};
                        Settings.ValidateBackup(row);pending.Add(row);
                    }
                }catch(Exception e){Log("SKIP: "+s.Label+" — "+e.Message);}
            }
            if(pending.Count==0){Log("No supported changes needed.");return;}
            if(pending.Count>200){Log("Select 200 or fewer changes to keep the recovery journal bounded.");return;}
            string summary=string.Join("\n",pending.Select(r=>"• "+Settings.Find(r.Id).Label).ToArray());
            if(MessageBox.Show(this,"Apply these "+pending.Count+" selected Windows preferences?\n\n"+summary+"\n\nA verified restore point and a saved backup are required. No performance gains are guaranteed.","Review changes",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes){Log("Cancelled.");return;}
            if(!Recovery.VerifyOrCreate(this,Log)) return;
            foreach(BackupRow row in pending)
                if(!ApplyOne(journal,row,Settings.Find(row.Id),Log)) break;
            Log("Saved changes: "+journal.Data.Changes.Count+". Windows or games may need restarting.");Scan();
        }
        // Use the identical transaction engine for the UI and isolated automated fixtures.
        // Returns false on a failed transaction, true for successfully applied or safely skipped.
        internal static bool ApplyOne(Journal journal,BackupRow row,Setting s,Action<string> log) {
            try {
                Settings.ValidateBackup(row);
                if(!Settings.Same(row.Id,s.Id)) throw new InvalidDataException("Apply setting mismatch");
                if(!Settings.Same(s.Read(),row.Before)){log("SKIP: changed since scan — "+s.Label);return true;}
                if(!Settings.Same(s.Desired(row.Before),row.After)){log("SKIP: prerequisites changed — "+s.Label);return true;}
                journal.Add(row); // Persist before writing any setting.
            }catch(Exception e){log("STOPPED before write: "+e.Message);return false;}
            try {
                s.Write(row.After);
                if(!Settings.Same(s.Read(),row.After))throw new InvalidOperationException("Readback mismatch");
                log("VERIFIED SET: "+s.Label);return true;
            }catch(Exception e) {
                log("FAILED: "+s.Label+" — "+e.Message);
                try{RestoreOne(journal,row,s);log("Original setting verified.");}
                catch(Exception recovery){log("Recovery needed; backup retained: "+recovery.Message);}
                return false;
            }
        }
        private void RevertOne(BackupRow row) {
            RestoreOne(journal,row,Settings.Find(row.Id));
        }
        internal static void RestoreOne(Journal journal,BackupRow row,Setting s) {
            Settings.ValidateBackup(row);
            if(!Settings.Same(row.Id,s.Id)) throw new InvalidDataException("Recovery setting mismatch");
            string current=s.Read();
            if(!Settings.Same(current,row.Before)) {
                if(!Settings.Same(current,row.After)) throw new InvalidOperationException("Setting changed independently; saved backup retained");
                s.Write(row.Before);
                if(!Settings.Same(s.Read(),row.Before))throw new InvalidOperationException("Revert readback mismatch");
            }
            journal.Remove(row);
        }
        private void Revert() {
            if(journal.Data.Changes.Count==0){Log("No saved changes.");return;}
            if(MessageBox.Show(this,"Revert FrameShift's saved settings? Changes made separately since optimisation will not be overwritten.","Confirm revert",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            foreach(BackupRow r in journal.Data.Changes.ToList().AsEnumerable().Reverse())
                try{RevertOne(r);Log("REVERTED: "+Settings.Find(r.Id).Label);}catch(Exception e){Log("NOT REVERTED: "+r.Id+" — "+e.Message);}
            Log("Saved changes: "+journal.Data.Changes.Count);Scan();
        }
    }
    internal static class Program {
        [STAThread] private static void Main(string[] args) {
            // Self-test is intentionally read-only; does not touch the user's system settings.
            if(args.Length==1 && args[0]=="--self-test") {
                try {
                    if(Settings.Base().Count!=18 || Settings.Base().Select(s=>s.Id).Distinct().Count()!=18) throw new Exception("Setting inventory");
                    if(!Settings.Same(null,null) || Settings.Same(null,"") || Settings.Numbers(Settings.ParseNumbers("6,10,1",3))!="6,10,1")throw new Exception("State serialization");
                    bool rejected=false;try{Settings.Find("unknown");}catch(InvalidDataException){rejected=true;}if(!rejected)throw new Exception("Unknown setting accepted");
                    rejected=false;try{Settings.Game(@"C:\Windows\not-a-game.exe");}catch(InvalidDataException){rejected=true;}if(!rejected)throw new Exception("Non-game path accepted");
                    // Journal validation is deliberately OS-independent and fails closed.
                    var invalid=new[]{
                        new BackupRow{Id="menu",Before="42",After="0"},
                        new BackupRow{Id="menu",Before="1",After="1"},
                        new BackupRow{Id="sticky",Before="16",After="0"},
                        new BackupRow{Id="mouse",Before="6,10,3",After="6,10,0"},
                        new BackupRow{Id="mouse",Before="6,10,2",After="1,10,0"},
                        new BackupRow{Id="power",Before="381b4222-f694-41f0-9685-ff5bb260df2e",After="a1841308-3541-4fab-bc81-f71556f20b4a"},
                        new BackupRow{Id=@"game:C:\Games\RobloxPlayerBeta.exe",Before=null,After="RUNASADMIN"}
                    };
                    foreach(BackupRow row in invalid) {
                        rejected=false;try{Settings.ValidateBackup(row);}catch(InvalidDataException){rejected=true;}
                        if(!rejected)throw new Exception("Invalid backup accepted: "+row.Id);
                    }
                    Settings.ValidateBackup(new BackupRow{Id="power",Before="381b4222-f694-41f0-9685-ff5bb260df2e",After="8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"});
                    Settings.ValidateBackup(new BackupRow{Id=@"game:C:\Games\RobloxPlayerBeta.exe",Before=null,After="~ DISABLEDXMAXIMIZEDWINDOWEDMODE"});
                    // Exercise persistent backup, locking, exact rollback and conflicting edits without touching Windows preferences.
                    string fixture=Path.Combine(Path.GetTempPath(),"FrameShift-test-"+Guid.NewGuid().ToString("N"));
                    try {
                        string current="1";
                        var setting=new Setting{Id="menu",Read=()=>current,Desired=old=>"0",Write=v=>current=v};
                        using(var j=new Journal(fixture)) {
                            Action<string> quiet=message=>Trace.WriteLine(message);
                            var change=new BackupRow{Id="menu",Before="1",After="0"};
                            var checkedWrite=new Setting{Id="menu",Label="Fixture",Read=()=>current,Desired=old=>"0",
                                Write=v=>{
                                    if(j.Data.Changes.Count!=1 || !File.ReadAllText(Path.Combine(fixture,"rollback.xml")).Contains("<Id>menu</Id>"))
                                        throw new Exception("Write preceded durable journal");
                                    current=v;
                                }};
                            if(!MainForm.ApplyOne(j,change,checkedWrite,quiet) || current!="0" || j.Data.Changes.Count!=1)
                                throw new Exception("Apply success or backup ordering");
                            MainForm.RestoreOne(j,change,setting);
                            // A stale read or changed prerequisites must never write a setting.
                            current="external";
                            if(!MainForm.ApplyOne(j,change,checkedWrite,quiet) || current!="external" || j.Data.Changes.Count!=0)
                                throw new Exception("Stale apply changed a preference");
                            current="1";
                            var prerequisite=new Setting{Id="menu",Read=()=>current,Desired=old=>"1",Write=v=>{throw new Exception("Unexpected write");}};
                            if(!MainForm.ApplyOne(j,change,prerequisite,quiet) || current!="1" || j.Data.Changes.Count!=0)
                                throw new Exception("Prerequisite check");
                            var refusesWrite=new Setting{Id="menu",Read=()=>current,Desired=old=>"0",Write=v=>{throw new IOException("Fixture failure");}};
                            if(MainForm.ApplyOne(j,change,refusesWrite,quiet) || current!="1" || j.Data.Changes.Count!=0)
                                throw new Exception("Failed apply cleanup");
                            var uncertainWrite=new Setting{Id="menu",Read=()=>current,Desired=old=>"0",Write=v=>current="external"};
                            if(MainForm.ApplyOne(j,change,uncertainWrite,quiet) || current!="external" || j.Data.Changes.Count!=1)
                                throw new Exception("Readback mismatch lost recovery journal");
                            current="1";MainForm.RestoreOne(j,change,setting);
                            if(!MainForm.ApplyOne(j,change,checkedWrite,quiet) || current!="0")
                                throw new Exception("Repeat apply");
                            bool duplicate=false;
                            try{j.Add(new BackupRow{Id="menu",Before="1",After="0"});}catch(InvalidDataException){duplicate=true;}
                            if(!duplicate || j.Data.Changes.Count!=1)throw new Exception("Duplicate backup accepted");
                            bool locked=false;
                            try {using(var second=new Journal(fixture)) {}} catch(IOException) {locked=true;}
                            if(!locked) throw new Exception("Journal lock");
                            current="0";
                        }
                        using(var j=new Journal(fixture)) {
                            if(j.Data.Changes.Count!=1)throw new Exception("Journal persistence");
                            MainForm.RestoreOne(j,j.Data.Changes[0],setting);
                            if(current!="1"||j.Data.Changes.Count!=0)throw new Exception("Exact rollback");
                            j.Add(new BackupRow{Id="menu",Before="1",After="0"});
                            current="external";
                            bool conflict=false;
                            try{MainForm.RestoreOne(j,j.Data.Changes[0],setting);}catch(InvalidOperationException){conflict=true;}
                            if(!conflict||current!="external"||j.Data.Changes.Count!=1)throw new Exception("Independent changes protected");
                            current="0";
                            var failedWrite=new Setting{Id="menu",Read=()=>current,Desired=old=>"0",Write=v=>{throw new IOException("fixture write failure");}};
                            bool writeFailed=false;
                            try{MainForm.RestoreOne(j,j.Data.Changes[0],failedWrite);}catch(IOException){writeFailed=true;}
                            if(!writeFailed || j.Data.Changes.Count!=1 || current!="0")throw new Exception("Failed rollback lost journal");
                            current="1";
                            MainForm.RestoreOne(j,j.Data.Changes[0],setting);
                        }
                        using(var j=new Journal(fixture)) if(j.Data.Changes.Count!=0)throw new Exception("Cleanup persistence");
                        // Foreign-user or malformed records cannot reach the recovery engine.
                        string path=Path.Combine(fixture,"rollback.xml");
                        using(var writer=File.Create(path)) new XmlSerializer(typeof(Backup)).Serialize(writer,new Backup {
                            UserSid="S-1-0-0",Changes=new List<BackupRow>{new BackupRow{Id="menu",Before="1",After="0"}}
                        });
                        rejected=false;try{using(var j=new Journal(fixture)) {}}catch(InvalidDataException){rejected=true;}
                        if(!rejected)throw new Exception("Foreign account journal accepted");
                        using(var writer=File.Create(path)) new XmlSerializer(typeof(Backup)).Serialize(writer,new Backup {
                            UserSid=WindowsIdentity.GetCurrent().User.Value,Changes=new List<BackupRow>{new BackupRow{Id="menu",Before="42",After="0"}}
                        });
                        rejected=false;try{using(var j=new Journal(fixture)) {}}catch(InvalidDataException){rejected=true;}
                        if(!rejected)throw new Exception("Malformed journal accepted");
                    } finally {if(Directory.Exists(fixture)) Directory.Delete(fixture,true);}
                    // Native read-only probe confirms Windows power APIs work; no plan changes.
                    Guid active;
                    if(!Guid.TryParse(Native.ActivePower(),out active)||!Native.HasPower(active))throw new Exception("Active power plan");
                    Environment.ExitCode=0;
                }catch(Exception error) {Trace.WriteLine(error.ToString());Environment.ExitCode=1;} return;
            }
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            try {
                using(WindowsIdentity identity=WindowsIdentity.GetCurrent()) {
                    if(!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) {
                        MessageBox.Show("FrameShift needs administrator access for verified Windows restore points. No changes made.","FrameShift",MessageBoxButtons.OK,MessageBoxIcon.Warning);return;
                    }
                }
                using(var j=new Journal()) Application.Run(new MainForm(j));
            } catch(Exception e) {MessageBox.Show("FrameShift could not start safely: "+e.Message+"\nNo new settings changes were initiated.","FrameShift",MessageBoxButtons.OK,MessageBoxIcon.Error);}
        }
    }
}
