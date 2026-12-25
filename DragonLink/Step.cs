using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Xml;
using System.Xml.Linq;

// Only typed, finite input steps cross the boundary. No raw serial command API.
sealed class Step
{
    public int Ms, Gap, X, Y, Buttons, Wheel;
    public string Keys, Keyboard;
    public bool AltClick { get { return Keys=="ALT"; } }
    const string Allowed = "ABDEFJMQRSTVWXZ1234";

    static Dictionary<string,XElement> Members(XElement node, params string[] fields)
    {
        if ((string)node.Attribute("type") != "object") throw new FormatException("Expected object");
        var result = new Dictionary<string,XElement>();
        foreach (var field in node.Elements()) {
            string name = field.Name.ToString();
            if (!fields.Contains(name) || result.ContainsKey(name))
                throw new FormatException("Unknown or duplicate field: " + name);
            result.Add(name, field);
        }
        return result;
    }

    static int Number(Dictionary<string,XElement> fields, string name, int fallback, int lo, int hi)
    {
        XElement val;
        if (!fields.TryGetValue(name, out val)) return fallback;
        int n;
        if ((string)val.Attribute("type") != "number" ||
            !int.TryParse(val.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n) ||
            n < lo || n > hi)
            throw new FormatException(name + " must be an integer in " + lo + ".." + hi);
        return n;
    }

    static string Token(XElement val)
    {
        if ((string)val.Attribute("type") != "string") throw new FormatException("Expected string");
        return val.Value.ToUpperInvariant();
    }

    static byte Usage(string name)
    {
        if (name == "ESC") return 41;
        if (name == "SPACE") return 44;
        if (name.Length != 1 || !Allowed.Contains(name))
            throw new FormatException("Unsupported key");
        char c = name[0];
        return (byte)(c >= 'A' ? c - 'A' + 4 : c - '1' + 30);
    }

    Step(XElement node)
    {
        var f = Members(node, "keys", "button", "dx", "dy", "ms", "gap_ms", "wheel");
        Ms = Number(f,"ms",80,20,2500);
        Gap = Number(f,"gap_ms",0,0,1500);
        X = Number(f,"dx",0,-1600,1600);
        Y = Number(f,"dy",0,-1600,1600);
        Buttons = Array.IndexOf(new[]{"NONE","LEFT","RIGHT"}, f.ContainsKey("button") ? Token(f["button"]) : "NONE");
        if (Buttons < 0) throw new FormatException("button must be none, left or right");
        var keys = new List<string>();
        if (f.ContainsKey("keys")) {
            if ((string)f["keys"].Attribute("type") != "array") throw new FormatException("keys must be an array");
            keys.AddRange(f["keys"].Elements().Select(Token));
        }
        if (keys.Distinct().Count()!=keys.Count || (keys.Contains("W") && keys.Contains("S")) ||
            (keys.Contains("A") && keys.Contains("D"))) throw new FormatException("Repeated or opposite keys");
        byte[] bytes = new byte[8];
        if(f.ContainsKey("wheel")) {
            Wheel=Number(f,"wheel",0,-6,6);
            if(Wheel==0 || keys.Count!=0 || Buttons!=0 || X!=0 || Y!=0 || Ms<80)
                throw new FormatException("Use a standalone wheel step with 1..6 signed ticks, 80..2500 ms");
            Keys="WHEEL";
            Keyboard="0000000000000000";
            return;
        }
        if(keys.Contains("ALT")) {
            if(keys.Count!=1 || Buttons!=1 || Math.Max(Math.Abs(X),Math.Abs(Y))<=6 || Ms<500)
                throw new FormatException("ALT requires only a motion then left click, 500..2500 ms");
            bytes[0]=4;
            Keys="ALT";
            Keyboard=BitConverter.ToString(bytes).Replace("-","");
            return;
        }
        int offset = 2;
        foreach(string name in keys) {
            if (name=="SHIFT") { bytes[0]=2; continue; }
            if (offset>=8) throw new FormatException("At most six regular keys");
            bytes[offset++] = Usage(name);
        }
        if (offset==2 && (bytes[0]!=0 || (X==0 && Y==0 && Buttons==0)))
            throw new FormatException("Empty input or standalone SHIFT");
        Keys = keys.Count==0 ? "-" : string.Join("+",keys);
        Keyboard = BitConverter.ToString(bytes).Replace("-","");
    }

    public static List<Step> Parse(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length > 8192) throw new FormatException("Expected 1..8192 bytes of UTF-8 JSON");
        var quota = new XmlDictionaryReaderQuotas { MaxDepth = 8, MaxStringContentLength = 128 };
        XElement root;
        using(var r = JsonReaderWriterFactory.CreateJsonReader(bytes,quota)) {
            root = XElement.Load(r);
        }
        var f = Members(root,"steps");
        if (!f.ContainsKey("steps") || (string)f["steps"].Attribute("type")!="array")
            throw new FormatException("Expected a steps array");
        var result = f["steps"].Elements().Select(n=>new Step(n)).ToList();
        if(result.Count<1 || result.Count>12 || result.Sum(s=>s.Ms+s.Gap)>6000)
            throw new FormatException("Use 1..12 steps, at most 6000 ms including gaps");
        if(result.Count>1 && result.Any(s=>s.AltClick))
            throw new FormatException("An ALT click must be the only step");
        return result;
    }

    // WHEEL uses the final wire slot for signed ticks, never pointer Y.
    public string Args {get{return Ms+" "+Keys+" "+Buttons+" "+X+" "+(Wheel!=0?Wheel:Y);}}
    public string Expected {get{return Keyboard+" "+Buttons+" "+X+" "+(Wheel!=0?Wheel:Y)+" "+Ms+(Wheel!=0?" WHEEL":"");}}
    public object Preview(int n)
    {
        if(Wheel!=0) return new {seq=n,keys="-",ms=Ms,keyboard_hex=Keyboard,buttons=0,dx=0,dy=0,wheel=Wheel,gap_ms=Gap};
        if(AltClick) return new {seq=n,keys=Keys,ms=Ms,keyboard_hex=Keyboard,buttons=Buttons,dx=X,dy=Y,gap_ms=Gap,
                                gesture="alt_move_then_left_click",move_ms=Ms-400};
        return new {seq=n,keys=Keys,ms=Ms,keyboard_hex=Keyboard,buttons=Buttons,dx=X,dy=Y,gap_ms=Gap};
    }
}
