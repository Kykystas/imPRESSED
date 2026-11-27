using System;
using System.IO;
using System.Reflection;
class LocalizationTests
{
    static int count;
    static void Assert(bool value,string name){if(!value)throw new Exception(name);count++;Console.WriteLine("PASS "+name);}
    [STAThread]static void Main()
    {
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("VideoCompressor.English"))using(var reader=new StreamReader(stream))
        {
            string line;int rows=0;
            while((line=reader.ReadLine())!=null)
            {
                int tab=line.IndexOf('\t');if(tab<=0)continue;string ru=line.Substring(0,tab),en=line.Substring(tab+1);
                if(L.Translate(ru,true)!=en)throw new Exception("English mismatch: "+ru+" -> "+L.Translate(ru,true));
                if(L.Translate(en,false)!=ru)throw new Exception("Russian mismatch: "+en+" -> "+L.Translate(en,false));rows++;
                if(L.Translate(ru,false)!=ru)throw new Exception("Russian text changed in Russian mode: "+ru);
            }
            Assert(rows>180,"translation catalog round-trips all "+rows+" entries");
        }
        Assert(L.Translate("Дорожка 2 · Готово",true)=="Track 2 · Готово","track metadata remains unchanged");
        Assert(L.Translate("Объединить дорожки 1 + 2",true)=="Mix tracks 1 + 2","mix option is translated");
        Assert(L.Translate("Mix tracks 1 + 2",false)=="Объединить дорожки 1 + 2","mix option returns to Russian");
        Assert(L.Translate("Готово.mp4",true)=="Готово.mp4","user filename remains unchanged");
        Assert(L.Translate(@"C:\Users\Someone\Готово\video.mp4",true)==@"C:\Users\Someone\Готово\video.mp4","user path remains unchanged");
        Assert(L.Translate("1 / 2 · Готово.mp4 · Проверка результата",true)=="1 / 2 · Готово.mp4 · Verifying result","queue progress preserves filename while translating stage");
        Assert(L.Translate("В очереди: 3 · Готово: 2 · Ошибок: 1",true)=="Queued: 3 · Done: 2 · Errors: 1","queue counters are translated");
        Assert(L.Translate("Vibecoded by Kykystas",false)=="Vibecoded by Kykystas","credit stays exact in both languages");
        Assert(L.Translate("Лимит размера",true)=="Size limit","size label is translated");
        Assert(L.Translate("imPRESSED",false)=="imPRESSED","application brand remains unchanged");
        Assert(L.Translate("Язык / Language",true)=="Язык / Language","language selector remains bilingual");
        string hint="Пробел: пауза · ← →: 1 с · Shift + ← →: 5 с · Home / End: края";
        Assert(L.Translate(hint,false)==hint&&L.Translate(L.Translate(hint,true),false)==hint,"Home and End key names survive Russian mode and round-trip");
        Console.WriteLine("Localization checks passed: "+count);
    }
}
