using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Neon {
    static class Language {
        public static readonly Dictionary<string,string> Names=new Dictionary<string,string>{
            {"zh-CN","简体中文"},{"en","English"},{"ko","한국어"},{"ja","日本語"}
        };
        static readonly Dictionary<string,string[]> Catalog=Load();
        static Dictionary<string,string[]> Load() {
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("SideMeter.Locales"))
            using(var reader=new StreamReader(stream))
                return new JavaScriptSerializer().Deserialize<Dictionary<string,string[]>>(reader.ReadToEnd());
        }
        public static bool Valid(string code) { return code!=null && Names.ContainsKey(code); }
        public static string Text(string code,string source) {
            string[] row;
            if(code=="zh-CN" || !Catalog.TryGetValue(source,out row)) return source;
            switch(code) {
                case "en": return row[0]; case "ko": return row[1]; case "ja": return row[2]; default: return source;
            }
        }
        static readonly string[] SampleFields={"sensorStatus","clockLabel","diskBus","diskStatus","systemDisk","pagefile","pci"};
        static readonly string[] Templates={"正在采集 · {0} / 4 项可用","PawnIO 安装失败，错误码 {0}。","总线 {0} · 设备 {1} · 功能 {2}"};
        static readonly Regex[] Patterns=Templates.Select(t=>new Regex("^"+Regex.Replace(Regex.Escape(t),@"\\\{\d+\}",m=>@"([0-9]+)")+"$")).ToArray();
        static readonly Dictionary<string,string> AdapterNames=BuildAdapterNames();
        static Dictionary<string,string> BuildAdapterNames() {
            var names=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var key in new[]{"以太网","无线局域网"}) {
                names[key]=key;
                foreach(var alias in Catalog[key]) names[alias]=key;
            }
            names["WLAN"]="无线局域网";
            return names;
        }
        static readonly Regex AdapterNumber=new Regex(@" [0-9]+$");
        static string AdapterLabel(string code,string name) {
            var number=AdapterNumber.Match(name);
            var stem=number.Success?name.Substring(0,number.Index):name;
            string key;
            return AdapterNames.TryGetValue(stem,out key)?Text(code,key)+number.Value:name;
        }
        public static void LocalizeSample(string code,Dictionary<string,object> data) {
            object name;
            if(data.TryGetValue("network",out name) && name is string)
                data["networkLabel"]=AdapterLabel(code,(string)name);
            if(code=="zh-CN") return;
            foreach(var key in SampleFields) {
                object value;
                if(!data.TryGetValue(key,out value) || !(value is string)) continue;
                var original=(string)value;
                var translated=Text(code,original);
                if(original==translated && (key=="sensorStatus" || key=="pci")) {
                    for(int i=0;i<Patterns.Length;i++) {
                        var match=Patterns[i].Match(original);
                        if(!match.Success) continue;
                        translated=String.Format(Text(code,Templates[i]),match.Groups.Cast<Group>().Skip(1).Select(g=>(object)g.Value).ToArray());
                        break;
                    }
                }
                data[key]=translated;
            }
        }
    }
}
