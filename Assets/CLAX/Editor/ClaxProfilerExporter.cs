#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEditor.Profiling;
using UnityEditorInternal;
using UnityEngine;

namespace CLAX.EditorTools
{
    public sealed class ClaxProfilerExporter : EditorWindow
    {
        string source = "", destination = "", filter = "CLAX";
        bool recursive = true;
        [MenuItem("CLAX/Profiler Exporter")]
        static void Open() => GetWindow<ClaxProfilerExporter>("CLAX Profiler Exporter");
        void OnGUI()
        {
            EditorGUILayout.HelpBox("Save any unsaved Profiler recording first. Export replaces the current Profiler history and stops recording. Source captures are not modified.", MessageType.Warning);
            Folder("Capture folder", ref source);
            Folder("Output folder", ref destination);
            recursive = EditorGUILayout.Toggle("Include subfolders", recursive);
            filter = EditorGUILayout.TextField("Marker contains (blank = all)", filter);
            using (new EditorGUI.DisabledScope(!Directory.Exists(source) || !Directory.Exists(destination) || EditorApplication.isPlayingOrWillChangePlaymode))
                if (GUILayout.Button("Export captures") && EditorUtility.DisplayDialog("Replace Profiler history?", "Save any unsaved recording before continuing.", "Export", "Cancel"))
                    Export();
        }
        static void Folder(string label, ref string path)
        {
            EditorGUILayout.BeginHorizontal();
            path = EditorGUILayout.TextField(label, path);
            if (GUILayout.Button("Browse", GUILayout.Width(65)))
            {
                var p = EditorUtility.OpenFolderPanel(label, path, "");
                if (!string.IsNullOrEmpty(p)) path = p;
            }
            EditorGUILayout.EndHorizontal();
        }
        // Exact counter names; missing values are omitted, not inferred.
        static readonly string[] Counters = { "CPU Main Thread Frame Time", "CPU Render Thread Frame Time", "GPU Frame Time", "Draw Calls Count", "Batches Count", "SetPass Calls Count", "Triangles Count", "Vertices Count", "GC Allocated In Frame", "Total Used Memory", "Total Reserved Memory", "Gfx Used Memory", "Gfx Reserved Memory" };
        static string Unit(string name) => name.EndsWith("Frame Time", StringComparison.Ordinal) ? "ns" : name.Contains("Memory") || name == "GC Allocated In Frame" ? "bytes" : "count";
        static string Cell(object value) => "\"" + (Convert.ToString(value, CultureInfo.InvariantCulture) ?? "").Replace("\"", "\"\"") + "\"";
        static void Row(StreamWriter w, params object[] cells) => w.WriteLine(string.Join(",", cells.Select(Cell)));
        static double Quantile(List<double> sorted, double p)
        {
            double i = (sorted.Count - 1) * p;
            int lo = (int)i, hi = Math.Min(lo + 1, sorted.Count - 1);
            return sorted[lo] + (sorted[hi] - sorted[lo]) * (i - lo);
        }
        static void Metric(StreamWriter w, Dictionary<string,List<double>> stats, int frame, string name, string unit, double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0) return;
            Row(w, frame, name, unit, value);
            string key = name + "\t" + unit;
            if (!stats.TryGetValue(key, out var list)) stats[key] = list = new List<double>();
            list.Add(value);
        }
        void Export()
        {
            string root = null;
            try
            {
                var files = Directory.GetFiles(source, "*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                    .Where(p => string.Equals(Path.GetExtension(p), ".data", StringComparison.OrdinalIgnoreCase)).OrderBy(p => p, StringComparer.Ordinal).ToArray();
                if (files.Length == 0) { EditorUtility.DisplayDialog("CLAX", "No .data captures found.", "OK"); return; }
                root = Path.Combine(destination, "CLAX_Export_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N").Substring(0,8));
                Directory.CreateDirectory(root);
                ProfilerDriver.enabled = false;
                using (var report = new StreamWriter(Path.Combine(root, "captures.csv")))
                {
                    Row(report, "capture_id", "source_path", "status", "detail", "editor_version");
                    for (int i = 0; i < files.Length; i++)
                    {
                        string id =
                            (i + 1).ToString("D4", CultureInfo.InvariantCulture)
                            + "_"
                            + Path.GetFileNameWithoutExtension(files[i]);
                        string folder = Path.Combine(root, id);
                        Directory.CreateDirectory(folder);
                        try
                        {
                            if (EditorUtility.DisplayCancelableProgressBar("CLAX export", Path.GetFileName(files[i]), (float)i/files.Length)) throw new OperationCanceledException();
                            ExportCapture(files[i], folder, i, files.Length);
                            Row(report, id, files[i], "complete", "", Application.unityVersion);
                        }
                        catch (OperationCanceledException) { Row(report, id, files[i], "cancelled", "Partial files must not be used", Application.unityVersion); break; }
                        catch (Exception ex) { Row(report, id, files[i], "failed", ex.ToString(), Application.unityVersion); Debug.LogException(ex); }
                        report.Flush();
                    }
                }
                Debug.Log("[CLAX][ProfilerExporter] Output: " + root);
                EditorUtility.RevealInFinder(root);
            }
            catch (Exception ex) { Debug.LogException(ex); }
            finally { EditorUtility.ClearProgressBar(); }
        }
        void ExportCapture(string path, string folder, int fileIndex, int fileCount)
        {
            ProfilerDriver.ClearAllFrames();
            ProfilerDriver.LoadProfile(path, false);
            int first = ProfilerDriver.firstFrameIndex, last = ProfilerDriver.lastFrameIndex;
            if (first < 0 || last < first) throw new InvalidDataException("No frames loaded.");
            var stats = new Dictionary<string,List<double>>();
            int validFrames = 0;
            using (var frames = new StreamWriter(Path.Combine(folder, "frames.csv")))
            using (var markers = new StreamWriter(Path.Combine(folder, "markers.csv")))
            using (var coverage = new StreamWriter(Path.Combine(folder, "coverage.csv")))
            {
                Row(frames, "frame", "metric", "unit", "value");
                Row(markers, "frame", "thread_index", "thread_group", "thread_name", "marker", "sample_count", "inclusive_sum_ms");
                Row(coverage, "frame", "valid", "threads");
                for (int f = first; f <= last; f++)
                {
                    if ((f-first)%16 == 0 && EditorUtility.DisplayCancelableProgressBar("CLAX export", Path.GetFileName(path) + " frame " + f, (fileIndex + (float)(f-first)/Math.Max(1,last-first+1))/fileCount)) throw new OperationCanceledException();
                    var seen = new HashSet<string>();
                    int threads = 0;
                    for (int t = 0; ; t++)
                    {
                        using (var view = ProfilerDriver.GetRawFrameDataView(f,t))
                        {
                            if (!view.valid) break;
                            threads++;
                            if (t == 0)
                            {
                                if (view.frameTimeMs > 0) Metric(frames,stats,f,"Recorded frame time","ms",view.frameTimeMs);
                                if (view.frameGpuTimeMs > 0) Metric(frames,stats,f,"Recorded GPU frame time","ms",view.frameGpuTimeMs);
                            }
                            foreach (string name in Counters)
                            {
                                if (seen.Contains(name)) continue;
                                int marker = view.GetMarkerId(name);
                                if (marker == FrameDataView.invalidMarkerId || !view.HasCounterValue(marker)) continue;
                                long value = view.GetCounterValueAsLong(marker);
                                if (value < 0 || (name.EndsWith("Frame Time", StringComparison.Ordinal) && value == 0)) continue;
                                Metric(frames,stats,f,name,Unit(name),value);
                                seen.Add(name);
                            }
                            var totals = new Dictionary<string,(int count,double ms)>();
                            var names = new Dictionary<int,string>();
                            for (int s = 0; s < view.sampleCount; s++)
                            {
                                int marker = view.GetSampleMarkerId(s);
                                if (!names.TryGetValue(marker,out string name)) names[marker] = name = view.GetSampleName(s);
                                if (string.IsNullOrEmpty(name) || name.IndexOf(filter ?? "",StringComparison.OrdinalIgnoreCase)<0) continue;
                                double ms = view.GetSampleTimeMs(s);
                                if (double.IsNaN(ms) || double.IsInfinity(ms) || ms < 0) continue;
                                totals.TryGetValue(name,out var total);
                                totals[name] = (total.count+1,total.ms+ms);
                            }
                            foreach (var pair in totals.OrderBy(p=>p.Key,StringComparer.Ordinal))
                                Row(markers,f,t,view.threadGroupName,view.threadName,pair.Key,pair.Value.count,pair.Value.ms);
                        }
                    }
                    if (threads > 0) validFrames++;
                    Row(coverage,f,threads>0,threads);
                }
            }
            if (validFrames == 0) throw new InvalidDataException("No valid frame views.");
            using (var summary = new StreamWriter(Path.Combine(folder,"summary.csv")))
            {
                Row(summary,"metric","unit","observations","valid_frames","mean","median","p95","p99","min","max");
                foreach (var pair in stats.OrderBy(p=>p.Key,StringComparer.Ordinal))
                {
                    var v=pair.Value; v.Sort(); var k=pair.Key.Split('\t');
                    Row(summary,k[0],k[1],v.Count,validFrames,v.Average(),Quantile(v,.5),Quantile(v,.95),Quantile(v,.99),v[0],v[v.Count-1]);
                }
                foreach (string name in Counters)
                    if (!stats.ContainsKey(name+"\t"+Unit(name))) Row(summary,name,Unit(name),0,validFrames,"","","","","","");
                foreach (string name in new[]{"Recorded frame time","Recorded GPU frame time"})
                    if (!stats.ContainsKey(name+"\tms")) Row(summary,name,"ms",0,validFrames,"","","","","","");
            }
            File.WriteAllText(Path.Combine(folder,"notes.txt"), "Schema: 1\nSource: "+path+"\nEditor version (not player version): "+Application.unityVersion+"\nFrame range: "+first+".."+last+"\nValid frames: "+validFrames+"\nMarker filter: "+filter+"\nCounter names and units require comparison with Profiler UI. Missing rows are unavailable, not zero. Marker sums are inclusive, may overlap or double-count nesting, and are not GPU timings. No automatic warmup trimming.\n");
        }
    }
}
#endif
