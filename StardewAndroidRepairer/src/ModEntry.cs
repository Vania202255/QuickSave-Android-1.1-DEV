using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using StardewModdingAPI;
using StardewModdingAPI.Events;

namespace StardewAndroidRepairer;

public sealed class ModEntry : Mod
{
    private bool ran;
    public override void Entry(IModHelper helper)
    {
        helper.Events.GameLoop.GameLaunched += this.OnGameLaunched;
        this.Monitor.Log("Stardew Android Repairer loaded; safe scan will run once.", LogLevel.Info);
    }

    private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
    {
        if (this.ran) return;
        this.ran = true;
        try
        {
            string modsRoot = Directory.GetParent(this.Helper.DirectoryPath)?.FullName
                ?? throw new InvalidOperationException("Cannot resolve Mods directory.");
            var lines = new List<string> {
                "STARDEW ANDROID REPAIRER — SAFE REPORT",
                "UTC: " + DateTime.UtcNow.ToString("O"),
                "SMAPI: " + Constants.ApiVersion,
                "Mods: " + modsRoot, "",
                "SAFETY: This build does not move, delete, rename, or overwrite any existing mod or save files."
            };
            if (!Directory.Exists(modsRoot)) lines.Add("ERROR: Mods directory missing or inaccessible.");
            else {
                lines.Add(""); lines.Add("MOD FOLDERS");
                foreach (string d in Directory.GetDirectories(modsRoot).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase))
                    lines.Add((File.Exists(Path.Combine(d,"manifest.json")) ? "[OK] " : "[CHECK] ") + Path.GetFileName(d) + (File.Exists(Path.Combine(d,"manifest.json")) ? " — manifest found" : " — manifest missing"));
                lines.Add(""); lines.Add("LOOSE ROOT FILES");
                foreach (string f in Directory.GetFiles(modsRoot).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase)) lines.Add("[CHECK] " + Path.GetFileName(f));
                string i18n = Path.Combine(modsRoot,"i18n");
                if (Directory.Exists(i18n)) {
                    lines.Add(""); lines.Add("[CHECK] Mods/i18n exists at root; owner cannot be safely inferred.");
                    foreach (string f in Directory.GetFiles(i18n,"*",SearchOption.AllDirectories).Take(100)) lines.Add("  " + Path.GetRelativePath(i18n,f));
                }
            }
            lines.Add(""); lines.Add("SMAPI ERROR EXTRACT");
            bool found=false;
            string[] candidates = { Path.Combine(Constants.LogDir,"SMAPI-latest.txt"), Path.Combine(Environment.CurrentDirectory,"ErrorLogs","SMAPI-latest.txt"), Path.Combine(Environment.CurrentDirectory,"SMAPI-latest.txt") };
            foreach(string log in candidates.Distinct(StringComparer.Ordinal)) try {
                if(!File.Exists(log)) continue; found=true; lines.Add("Source: "+log);
                foreach(string line in File.ReadLines(log).Where(x=>x.Contains("PatoShield",StringComparison.OrdinalIgnoreCase)||x.Contains("ERROR",StringComparison.OrdinalIgnoreCase)||x.Contains("Exception",StringComparison.OrdinalIgnoreCase)||x.Contains("i18n",StringComparison.OrdinalIgnoreCase)).TakeLast(160)) lines.Add(line);
            } catch(Exception ex) { lines.Add("Log read failed: "+ex.Message); }
            if(!found) lines.Add("SMAPI-latest.txt not found in standard locations.");
            lines.Add(""); lines.Add("This MVP reports findings only. It does not claim to repair PatoShield or modify saves.");
            string report=string.Join(Environment.NewLine,lines), name="StardewAndroidRepairer_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".txt";
            string[] destinations={"/storage/emulated/0/Download","/sdcard/Download",Path.Combine(this.Helper.DirectoryPath,"Reports")};
            string? saved=null;
            foreach(string dir in destinations) try { Directory.CreateDirectory(dir); saved=Path.Combine(dir,name); File.WriteAllText(saved,report,new UTF8Encoding(false)); break; } catch(Exception ex) { this.Monitor.Log("Cannot write "+dir+": "+ex.Message,LogLevel.Trace); }
            this.Monitor.Log(saved==null ? "Scan finished but report could not be written." : "Scan finished. Report: "+saved, saved==null?LogLevel.Error:LogLevel.Info);
        } catch(Exception ex) { this.Monitor.Log("Repairer failed: "+ex,LogLevel.Error); }
    }
}