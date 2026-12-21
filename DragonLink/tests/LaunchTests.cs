using System;
using System.Collections.Generic;
using System.IO;
static class LaunchTests
{
    static void TestLocalConfiguration()
    {
        foreach(string input in new[]{null,"","game",@"\\server\games",@"..\game"}) {
            try { GameLauncher.ResolveGame(input); throw new Exception("Accepted unsafe path"); }
            catch(InvalidOperationException) { }
        }
        string root=Path.Combine(Path.GetTempPath(),"Dragon Configuration "+Guid.NewGuid().ToString("N"));
        string path=Path.Combine(root,"board-id.txt");
        Directory.CreateDirectory(root);
        try {
            try { DragonLink.Bind(path,()=>"BAD"); throw new Exception("Invalid binding"); }
            catch(FormatException) { }
            if(File.Exists(path)) throw new Exception("Invalid ID persisted");
            DragonLink.Bind(path,()=>"0123456789ABCDEF");
            try {
                DragonLink.Bind(path,delegate{throw new Exception("Existing binding should reject before discovery");});
                throw new Exception("Binding overwritten");
            } catch(IOException) { }
            if(File.ReadAllText(path)!="0123456789ABCDEF") throw new Exception("Wrong binding");
            foreach(string name in new[]{"YuanShen","GenshinImpact"}) {
                string exe=Path.Combine(root,name+".exe");
                string data=Path.Combine(root,name+"_Data");
                File.WriteAllBytes(exe,new byte[0]);
                try { GameLauncher.ResolveGame(root); throw new Exception("Missing data accepted"); }
                catch(FileNotFoundException) { }
                Directory.CreateDirectory(data);
                if(GameLauncher.ResolveGame(root)!=exe) throw new Exception("Valid layout rejected");
                File.Delete(exe);
                Directory.Delete(data);
            }
            Console.WriteLine("Offline configuration: enrollment, privacy, launch path and client layouts passed");
        } finally {
            File.Delete(path);
            foreach(string name in new[]{"YuanShen","GenshinImpact"}) {
                File.Delete(Path.Combine(root,name+".exe"));
                string dir=Path.Combine(root,name+"_Data");
                if(Directory.Exists(dir)) Directory.Delete(dir);
            }
            Directory.Delete(root);
        }
    }
    static void RejectAim(int tx,int ty,int x,int y,bool arrived)
    {
        try { Game.ValidateAim(tx,ty,1024,768,x,y,arrived); }
        catch(OperationCanceledException) { return; }
        throw new Exception("Invalid pointer location accepted");
    }
    // Only delegates over simulated states. No game or device is touched.
    static void Main()
    {
        TestLocalConfiguration();
        int launches=0;
        bool running=false;
        var output=new Dictionary<string,object>();
        Action start=delegate { launches++; running=true; };
        GameLauncher.Ensure(output,()=>running,start,()=>false);
        if(launches!=1 || (bool)output["reused"] || (bool)output["game_foreground"] ||
           !(bool)output["launch_requested"] || !(bool)output["game_running"]) throw new Exception("first");
        output.Clear();
        GameLauncher.Ensure(output,()=>running,start,()=>true);
        if(launches!=1 || !(bool)output["reused"] || !(bool)output["game_foreground"] ||
           (bool)output["launch_requested"]) throw new Exception("reuse");
        output.Clear();
        try {
            GameLauncher.Ensure(output,()=>false,delegate{throw new OperationCanceledException();},()=>true);
            throw new Exception("cancellation ignored");
        } catch(OperationCanceledException) {
            if(output.ContainsKey("game_running")) throw new Exception("false success");
        }
        Console.WriteLine("Offline launcher: initial start, reuse and cancellation passed");
        Game.ValidateAim(6,6,1024,768,13,6,false);
        Game.ValidateAim(1017,761,1024,768,1023,755,true);
        RejectAim(5,25,80,40,false);
        RejectAim(50,762,80,40,false);
        RejectAim(90,85,96,91,false);
        RejectAim(72,80,79,80,true);
        RejectAim(72,80,72,73,true);
        Console.WriteLine("Offline Alt target: bounds, minimum motion and arrival tolerance passed");
    }
}
