#if CALIBRATION
using System.IO;
using System.Text.Json;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    internal void CheckPetLedgers(string output)
    {
        CheckPetDiscovery(output);
        var folder=Directory.CreateTempSubdirectory("ReverieThreePets").FullName;
        string Ledger(string name)=>Path.Combine(Directory.CreateDirectory(Path.Combine(folder,name)).FullName,"usage.jsonl");
        var whale=Ledger("one");
        var dragon=Ledger("two");
        var gemini=Ledger("three");
        var cache=Path.Combine(folder,"cache.json");
        var at=new DateTimeOffset(DateTime.Today.AddHours(8));
        static string Row(DateTimeOffset ts,string id,string? model,decimal? amount,string currency="CNY",string? origin=null)
            => JsonSerializer.Serialize(new {ts,model,attempt=new {responseId=id,origin=new {model=origin},
                charges=new[]{new {amount,quote=new {currency}}}}})+"\n";

        var service=new UsageService(whale,cache);
        UsageSnapshot Read(string? second,string? third)
        {
            var s=new UsageSnapshot { At=DateTime.Now };
            service.ReadPets(s,new(),second,third);
            return s;
        }
        try
        {
            File.WriteAllText(whale,Row(at,"w","deepseek-test",1m)+
                Row(at.AddMinutes(1),"w2","fresh",null)+Row(at.AddDays(-1),"w3","older",10m)+
                Row(at.AddSeconds(1).ToUniversalTime(),"w4","late-append",2m));
            File.WriteAllText(dragon,Row(at,"d"," ",0.5m,"USD","gpt-example"));
            File.WriteAllText(gemini,Row(at,"g","gemini-example",4m));
            File.WriteAllText(cache,"""{"version":3,"offset":1,"days":{}}""");
            var s=Read(dragon,gemini);
            Check(s.Whale!.Model=="fresh" && s.Whale.ModelAt==at.AddMinutes(1) && s.Whale.UnpricedWeek==1,
                "most recent model from ledger time including unpriced attempts");
            Check(s.Dragon.Model=="gpt-example" && s.GeminiPet.Model=="gemini-example" &&
                s.GeminiPetLinked && s.DragonLinked && !s.OverlappingLedgers,"three independent pet models");
            Check(s.Gemini.TodayCost==0.5m && s.GeminiPet.TodayCost==4m && s.Whale.TodayCost==3m &&
                s.Dragon.Display(7).TodayCost==3.5m && s.Coo.Display(7).TodayCost==10.5m,
                "three pet totals, USD secondary channel independent of Gemini pet");
            var reset=s.WithoutLinkedPets();
            Check(!reset.DragonLinked && !reset.GeminiPetLinked && reset.Coo==s.Whale && reset.Gemini.TodayCost==0 &&
                !reset.GeminiPet.Available && !reset.Dragon.Available && s.Coo.Display(7).TodayCost==10.5m &&
                s.GeminiPet.Available && s.Dragon.Available,"detaching optional ledgers leaves original snapshot intact");
            service=new UsageService(whale,cache);
            s=Read(null,null);
            Check(s.Whale!.Model=="fresh" && s.Whale.ModelAt==at.AddMinutes(1) && s.Coo.TodayCost==3m &&
                !s.GeminiPetLinked && !s.DragonLinked,"cache reload with both optional pets unlinked");
            var tail=Row(at.AddMinutes(2),"w5","newest",2m);
            File.AppendAllText(whale,tail[..^1]);
            Check(Read(null,null).Whale!.Model=="fresh","unterminated row cannot replace model");
            File.AppendAllText(whale,"\n");
            s=Read(null,null);
            Check(s.Whale!.Model=="newest" && s.Coo.TodayCost==5m && s.Coo.WeekCost==15m,"incremental model and charges");
            s=Read(dragon,dragon);
            Check(s.GeminiPetOverlap && !s.DragonOverlap && !s.GeminiPet.Available &&
                s.Coo.Display(7).TodayCost==8.5m,"Gemini cannot count Dragon file again");
            File.WriteAllText(gemini,Row(at,"d","gemini-example",9m));
            s=Read(dragon,gemini);
            Check(s.GeminiPetOverlap && !s.DragonOverlap && !s.GeminiPet.Available &&
                s.Coo.Display(7).TodayCost==8.5m,"same-size replacement detected and duplicate paid response blocked");
            File.WriteAllText(dragon,Row(at,"w","ghost",99m)+Row(at,"d","ghost",99m));
            s=Read(dragon,gemini);
            Check(s.DragonOverlap && !s.GeminiPetOverlap && !s.Dragon.Available &&
                s.GeminiPet.Available && s.Coo.TodayCost==14m,"rejected Dragon ledger cannot block valid Gemini");
            File.WriteAllText(gemini,Row(at,"w","gemini-example",9m));
            s=Read(null,gemini);
            Check(s.GeminiPetOverlap && s.Coo.TodayCost==5m,"Gemini copy of Whale rejected with no Dragon");
            File.WriteAllText(gemini,Row(at,"x",null,1m));
            s=Read(null,gemini);
            Check(s.GeminiPet.Available && s.GeminiPet.Model=="" && s.GeminiPet.ModelAt==null,
                "unknown model does not infer vendor from pet name or previous file");
            File.AppendAllText(gemini,Row(at.AddDays(1),"future","future",10m));
            s=Read(null,gemini);
            Check(s.GeminiPet.Model=="" && s.GeminiPet.DayCosts.Count==1,"future-day data kept out of today's pet view");
            File.Delete(gemini);
            s=Read(null,gemini);
            Check(s.GeminiPetLinked && !s.GeminiPet.Available && s.GeminiPet.Model=="" &&
                s.Coo.TodayCost==5m,"missing third ledger cannot reuse old model or totals");
            var modelOnly=JsonSerializer.Serialize(new { ts=at,attempt=new { model="preview-model" } });
            File.WriteAllText(gemini,"\uFEFF"+modelOnly+"\n");
            s=Read(null,gemini);
            Check(s.GeminiPet.Model=="preview-model" && s.GeminiPet.UnpricedWeek==1 &&
                s.Coo.TodayCost==5m,"BOM and unpriced model before charges arrive");
            File.AppendAllText(whale,Row(at.AddMinutes(3),"w6","dollar-test",0.25m,"USD"));
            s=Read(null,null).WithoutLinkedPets();
            Check(s.Gemini.TodayCost==0.25m && s.Coo.Display(7).TodayCost==6.75m,
                "default ledger retains its original USD amounts after unlink");
        }
        finally
        {
            foreach (var file in new[] {whale,dragon,gemini})
            {
                File.Delete(file);
                Directory.Delete(Path.GetDirectoryName(file)!);
            }
            File.Delete(cache);
            Directory.Delete(folder);
        }
    }

    private static void CheckPetDiscovery(string output)
    {
        // Windows may redirect TEMP through a junction, which discovery intentionally rejects.
        var root=Directory.CreateDirectory(Path.Combine(output,"ReverieDiscovery-"+Guid.NewGuid().ToString("N"))).FullName;
        var files=new List<string>();
        string Create(string profile)
        {
            var dir=Directory.CreateDirectory(Path.Combine(root,profile,"data"));
            var file=Path.Combine(dir.FullName,"usage.jsonl");
            files.Add(file);
            File.WriteAllText(file,"{}\n");
            return file;
        }
        try
        {
            Create(@"Coopanion\data\home\companion");
            Create(@"Gemini\data\home\companion");
            Create(@"Coopanion\data\home\dragon-backup");
            Check(PetDiscovery.Find(false,root)==null && PetDiscovery.Find(true,root)==null,
                "do not guess default, backups or unrelated service ledgers");
            var dragon=Create(@"Coopanion\data\home\dragon");
            var gemini=Create(@"Coopanion-Gemini\data\home\companion");
            Check(UsageService.SameLedger(PetDiscovery.Find(false,root),dragon) &&
                UsageService.SameLedger(PetDiscovery.Find(true,root),gemini),"explicitly named Coopanion pet profiles");
            Create(@"Coopanion-Dragon\data\home\companion");
            Check(PetDiscovery.Find(false,root)==null && UsageService.SameLedger(PetDiscovery.Find(true,root),gemini),
                "multiple candidates only disable the ambiguous pet");
            Create(@"Coopanion\data\home\gemini");
            Check(PetDiscovery.Find(true,root)==null,"ambiguous Gemini remains unlinked");
        }
        finally
        {
            foreach (var file in files) File.Delete(file);
            foreach (var dir in Directory.GetDirectories(root,"*",SearchOption.AllDirectories).OrderByDescending(x=>x.Length))
                Directory.Delete(dir);
            Directory.Delete(root);
        }
    }
}
#endif
