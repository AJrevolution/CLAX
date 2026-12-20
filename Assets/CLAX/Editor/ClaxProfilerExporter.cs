using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Unity.Profiling;
using Unity.Profiling.LowLevel;
using UnityEditor;
using UnityEditor.Profiling;
using UnityEditorInternal;
using UnityEngine;

namespace CLAX.EditorTools
{
    public sealed class ClaxProfilerExporter : EditorWindow
    {
        private static readonly string[] Counters =
        {
            "CPU Main Thread Frame Time", "CPU Render Thread Frame Time", "GPU Frame Time",
            "Draw Calls Count", "Batches Count", "SetPass Calls Count", "Triangles Count",
            "Vertices Count", "GC Allocated In Frame", "Total Used Memory", "Total Reserved Memory",
            "Gfx Used Memory", "Gfx Reserved Memory"
        };

        private string _source = "";
        private string _destination = "";
        private string _filter = "CLAX";
        private string _captureContext = "";
        private bool _recursive = true;

        private sealed class CounterSample
        {
            public int markerId;
            public string category;
            public string type;
            public string unit;
            public int threadIndex;
            public string threadGroup;
            public string threadName;
            public double? value;
            public string status;

            public string Descriptor => markerId + "|" + category + "|" + type + "|" + unit;
        }

        private sealed class Series
        {
            public readonly List<double> values = new List<double>();
            public readonly HashSet<string> descriptors = new HashSet<string>(StringComparer.Ordinal);
            public int ambiguous;
            public int rejected;
        }

        [MenuItem("CLAX/Profiler Exporter")]
        private static void Open() => GetWindow<ClaxProfilerExporter>("CLAX Profiler Exporter");

        private void OnGUI()
        {
            EditorGUILayout.HelpBox(
                "Save unsaved Profiler recordings first. Export stops recording and replaces Profiler history. " +
                "Source files are not modified. Choose an output folder outside the project.",
                MessageType.Warning);
            Folder("Capture folder", ref _source);
            Folder("Output folder", ref _destination);
            _recursive = EditorGUILayout.Toggle("Include subfolders", _recursive);
            _filter = EditorGUILayout.TextField("Marker contains (blank = all)", _filter);
            _captureContext = EditorGUILayout.TextField("Capture context (if known)", _captureContext);
            using (new EditorGUI.DisabledScope(!Directory.Exists(_source) ||
                !Directory.Exists(_destination) || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("Export captures") &&
                    EditorUtility.DisplayDialog("Replace Profiler history?",
                        "Recording will stop and the current history will be replaced.", "Export", "Cancel"))
                    Export();
            }
        }

        private static void Folder(string label, ref string path)
        {
            EditorGUILayout.BeginHorizontal();
            path = EditorGUILayout.TextField(label, path);
            if (GUILayout.Button("Browse", GUILayout.Width(65)))
            {
                string selected = EditorUtility.OpenFolderPanel(label, path, "");
                if (!string.IsNullOrEmpty(selected))
                    path = selected;
            }
            EditorGUILayout.EndHorizontal();
        }

        private static string Cell(object value)
        {
            string result = value is double d ? d.ToString("R", CultureInfo.InvariantCulture)
                : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
            return "\"" + result.Replace("\"", "\"\"") + "\"";
        }

        private static void Row(StreamWriter writer, params object[] cells)
        {
            writer.WriteLine(string.Join(",", cells.Select(Cell)));
        }

        private static ProfilerMarkerDataUnit ExpectedUnit(string name)
        {
            if (name.EndsWith("Frame Time", StringComparison.Ordinal))
                return ProfilerMarkerDataUnit.TimeNanoseconds;
            if (name.Contains("Memory") || name == "GC Allocated In Frame")
                return ProfilerMarkerDataUnit.Bytes;
            return ProfilerMarkerDataUnit.Count;
        }

        private static string UnitLabel(ProfilerMarkerDataUnit unit)
        {
            switch (unit)
            {
                case ProfilerMarkerDataUnit.TimeNanoseconds: return "ns";
                case ProfilerMarkerDataUnit.Bytes: return "bytes";
                case ProfilerMarkerDataUnit.Count: return "count";
                default: return unit.ToString();
            }
        }

        private static bool Valid(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0;
        }

        private static CounterSample ReadCounter(RawFrameDataView view,
            FrameDataView.MarkerInfo marker, int thread)
        {
            var sample = new CounterSample
            {
                markerId = marker.id,
                category = marker.category.ToString(CultureInfo.InvariantCulture),
                threadIndex = thread,
                threadGroup = view.threadGroupName,
                threadName = view.threadName,
                status = "unsupported_metadata"
            };

            try
            {
                sample.category += ":" + view.GetCategoryInfo(marker.category).name;
            }
            catch (ArgumentException)
            {
                // Keep the recorded category ID if its name is missing.
            }

            var metadata = marker.metadataInfo;
            if (metadata == null || metadata.Length != 1)
                return sample;

            var meta = metadata[0];
            sample.type = meta.type.ToString();
            sample.unit = UnitLabel(meta.unit);
            if (meta.unit != ExpectedUnit(marker.name))
            {
                sample.status = "unexpected_unit";
                return sample;
            }

            double value;
            switch (meta.type)
            {
                case ProfilerMarkerDataType.Int32:
                    value = view.GetCounterValueAsInt(marker.id);
                    break;
                case ProfilerMarkerDataType.Int64:
                    long integer = view.GetCounterValueAsLong(marker.id);
                    if (integer > 9007199254740991L)
                    {
                        sample.status = "integer_exceeds_exact_double_range";
                        return sample;
                    }
                    value = integer;
                    break;
                case ProfilerMarkerDataType.UInt32:
                case ProfilerMarkerDataType.UInt64:
                    value = view.GetCounterValueAsDouble(marker.id);
                    if (value > 9007199254740991d)
                    {
                        sample.status = "integer_exceeds_exact_double_range";
                        return sample;
                    }
                    break;
                case ProfilerMarkerDataType.Float:
                case ProfilerMarkerDataType.Double:
                    value = view.GetCounterValueAsDouble(marker.id);
                    break;
                default:
                    sample.status = "unsupported_type";
                    return sample;
            }

            if (!Valid(value))
            {
                sample.status = "invalid_value";
                return sample;
            }

            sample.value = value;
            // Zero timing is retained in provenance but excluded from timing statistics.
            sample.status = meta.unit == ProfilerMarkerDataUnit.TimeNanoseconds && value == 0
                ? "zero_timing_unverified" : "candidate";
            return sample;
        }

        private static void RecordMetric(StreamWriter frames, Series series, int frame,
            string name, string unit, double value)
        {
            Row(frames, frame, name, unit, value);
            series.values.Add(value);
        }

        private static void ExportCounters(StreamWriter frames, StreamWriter sources, int frame,
            Dictionary<string, List<CounterSample>> observations, Dictionary<string, Series> series)
        {
            foreach (string name in Counters)
            {
                if (!observations.TryGetValue(name, out var samples))
                    continue;

                CounterSample first = samples[0];
                bool allValid = samples.All(s => s.status == "candidate");
                bool same = samples.All(s => s.markerId == first.markerId &&
                    s.Descriptor == first.Descriptor && s.value == first.value);
                bool accepted = allValid && same;
                Series target = series[name];
                if (accepted)
                {
                    target.descriptors.Add(first.Descriptor);
                    RecordMetric(frames, target, frame, name, first.unit, first.value.Value);
                }
                else if (samples.Count > 1 && !same)
                    target.ambiguous++;
                else
                    target.rejected++;

                for (int i = 0; i < samples.Count; i++)
                {
                    CounterSample s = samples[i];
                    string disposition = accepted
                        ? (samples.Count == 1 ? "selected" : i == 0 ? "selected_repeated" : "repeated")
                        : (!same ? "ambiguous" : "omitted");
                    Row(sources, frame, name, s.markerId, s.category, s.type, s.unit,
                        s.threadIndex, s.threadGroup, s.threadName, s.value,
                        s.status, disposition);
                }
            }
        }

        private static double Quantile(List<double> sorted, double p)
        {
            double i = (sorted.Count - 1) * p;
            int lo = (int)i, hi = Math.Min(lo + 1, sorted.Count - 1);
            return sorted[lo] + (sorted[hi] - sorted[lo]) * (i - lo);
        }

        private static bool InsideProject(string path)
        {
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string candidate = Path.GetFullPath(path)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(candidate, project, StringComparison.OrdinalIgnoreCase) ||
                candidate.StartsWith(project + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private void Export()
        {
            string root = null;
            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode)
                    throw new InvalidOperationException("Export outside Play Mode.");
                if (InsideProject(_destination))
                    throw new InvalidOperationException("Choose an output folder outside the Unity project.");

                string[] files = Directory.GetFiles(Path.GetFullPath(_source), "*",
                        _recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                    .Where(p => string.Equals(Path.GetExtension(p), ".data", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(p => p, StringComparer.Ordinal).ToArray();
                if (files.Length == 0)
                {
                    EditorUtility.DisplayDialog("CLAX", "No .data captures found.", "OK");
                    return;
                }

                root = Path.Combine(Path.GetFullPath(_destination),
                    "CLAX_Export_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) +
                    "_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                Directory.CreateDirectory(root);
                ProfilerDriver.enabled = false;

                using (var report = new StreamWriter(Path.Combine(root, "captures.csv")))
                {
                    Row(report, "capture_id", "source_path", "status", "detail",
                        "editor_version", "first_frame", "last_frame", "valid_frames", "capture_context");
                    bool cancelled = false;
                    for (int i = 0; i < files.Length; i++)
                    {
                        string id = (i + 1).ToString("D4", CultureInfo.InvariantCulture);
                        string file = files[i];
                        string status, detail = "";
                        int? first = null, last = null, valid = null;
                        if (cancelled)
                        {
                            status = "not_processed";
                            detail = "Previous capture cancelled.";
                        }
                        else
                        {
                            try
                            {
                                CheckProgress(file, (float)i / files.Length);
                                string folder = Path.Combine(root, id);
                                Directory.CreateDirectory(folder);
                                var result = ExportCapture(file, folder, i, files.Length);
                                first = result.first;
                                last = result.last;
                                valid = result.valid;
                                status = "complete";
                            }
                            catch (OperationCanceledException)
                            {
                                cancelled = true;
                                status = "cancelled";
                                detail = "Partial files must not be used.";
                            }
                            catch (Exception ex)
                            {
                                status = "failed";
                                detail = ex.ToString();
                                Debug.LogException(ex);
                                ProfilerDriver.ClearAllFrames();
                            }
                        }

                        Row(report, id, file, status, detail, Application.unityVersion,
                            first, last, valid, _captureContext);
                        report.Flush();
                    }
                }

                Debug.Log("[CLAX][ProfilerExporter] Output: " + root);
                EditorUtility.RevealInFinder(root);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                if (root != null)
                    Debug.LogWarning($"[CLAX][ProfilerExporter] Incomplete export: {root}");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        private static void CheckProgress(string detail, float progress)
        {
            if (EditorUtility.DisplayCancelableProgressBar("CLAX export", detail, progress))
                throw new OperationCanceledException();
        }

        private (int first, int last, int valid) ExportCapture(
            string path, string folder, int fileIndex, int fileCount)
        {
            ProfilerDriver.ClearAllFrames();
            if (!ProfilerDriver.LoadProfile(path, false))
                throw new InvalidDataException("Profiler capture could not be loaded.");

            int first = ProfilerDriver.firstFrameIndex;
            int last = ProfilerDriver.lastFrameIndex;
            if (first < 0 || last < first)
                throw new InvalidDataException("No frames loaded.");

            var series = Counters.ToDictionary(name => name, name => new Series(), StringComparer.Ordinal);
            series.Add("Recorded frame time", new Series());
            series.Add("Recorded GPU frame time", new Series());
            var markerInfo = new List<FrameDataView.MarkerInfo>();
            var selectedMarkers = new List<FrameDataView.MarkerInfo>();
            int validFrames = 0;

            using (var frames = new StreamWriter(Path.Combine(folder, "frames.csv")))
            using (var markers = new StreamWriter(Path.Combine(folder, "markers.csv")))
            using (var coverage = new StreamWriter(Path.Combine(folder, "coverage.csv")))
            using (var sources = new StreamWriter(Path.Combine(folder, "counter_sources.csv")))
            {
                Row(frames, "frame", "metric", "unit", "value");
                Row(markers, "frame", "thread_index", "thread_group", "thread_name", "marker",
                    "sample_count", "inclusive_sum_ms", "marker_id");
                Row(coverage, "frame", "valid", "threads");
                Row(sources, "frame", "metric", "marker_id", "category", "type", "unit",
                    "thread_index", "thread_group", "thread_name", "value", "status", "disposition");

                for (int f = first; f <= last; f++)
                {
                    if ((f - first) % 16 == 0)
                        CheckProgress(Path.GetFileName(path) + " frame " + f,
                            (fileIndex + (float)(f - first) / Math.Max(1, last - first + 1)) / fileCount);

                    var observations = new Dictionary<string, List<CounterSample>>(StringComparer.Ordinal);
                    int threads = 0;
                    for (int t = 0; ; t++)
                    {
                        using (var view = ProfilerDriver.GetRawFrameDataView(f, t))
                        {
                            if (!view.valid)
                                break;
                            threads++;

                            if (t == 0)
                            {
                                if (Valid(view.frameTimeMs) && view.frameTimeMs > 0)
                                    RecordMetric(frames, series["Recorded frame time"], f,
                                        "Recorded frame time", "ms", view.frameTimeMs);
                                if (Valid(view.frameGpuTimeMs) && view.frameGpuTimeMs > 0)
                                    RecordMetric(frames, series["Recorded GPU frame time"], f,
                                        "Recorded GPU frame time", "ms", view.frameGpuTimeMs);

                                markerInfo.Clear();
                                selectedMarkers.Clear();
                                view.GetMarkers(markerInfo);
                                foreach (var marker in markerInfo)
                                    if ((marker.flags & MarkerFlags.Counter) != 0 &&
                                        Counters.Contains(marker.name))
                                        selectedMarkers.Add(marker);
                            }

                            foreach (var marker in selectedMarkers)
                            {
                                if (!view.HasCounterValue(marker.id))
                                    continue;
                                if (!observations.TryGetValue(marker.name, out var list))
                                    observations[marker.name] = list = new List<CounterSample>();
                                list.Add(ReadCounter(view, marker, t));
                            }

                            var totals = new Dictionary<int, (string name, int count, double ms)>();
                            var names = new Dictionary<int, string>();
                            for (int s = 0; s < view.sampleCount; s++)
                            {
                                int marker = view.GetSampleMarkerId(s);
                                if (!names.TryGetValue(marker, out string name))
                                    names[marker] = name = view.GetSampleName(s);
                                if (string.IsNullOrEmpty(name) ||
                                    name.IndexOf(_filter ?? "", StringComparison.OrdinalIgnoreCase) < 0)
                                    continue;

                                double ms = view.GetSampleTimeMs(s);
                                if (!Valid(ms))
                                    continue;
                                totals.TryGetValue(marker, out var total);
                                totals[marker] = (name, total.count + 1, total.ms + ms);
                            }

                            foreach (var pair in totals.OrderBy(p => p.Key))
                                Row(markers, f, t, view.threadGroupName, view.threadName,
                                    pair.Value.name, pair.Value.count, pair.Value.ms, pair.Key);
                        }
                    }

                    ExportCounters(frames, sources, f, observations, series);
                    if (threads > 0)
                        validFrames++;
                    Row(coverage, f, threads > 0, threads);
                }
            }

            if (validFrames == 0)
                throw new InvalidDataException("No valid frame views.");

            using (var summary = new StreamWriter(Path.Combine(folder, "summary.csv")))
            {
                Row(summary, "metric", "unit", "observations", "valid_frames", "mean",
                    "median", "p95", "p99", "min", "max", "sample_stddev",
                    "ambiguous_frames", "rejected_frames", "status");
                foreach (var pair in series.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    string name = pair.Key;
                    Series metric = pair.Value;
                    string unit = name.StartsWith("Recorded ", StringComparison.Ordinal)
                        ? "ms" : UnitLabel(ExpectedUnit(name));
                    List<double> values = metric.values;
                    string status = metric.descriptors.Count > 1 ? "mixed_descriptor"
                        : values.Count == 0 ? "unavailable" : "unverified";
                    if (values.Count == 0 || metric.descriptors.Count > 1)
                    {
                        Row(summary, name, unit, values.Count, validFrames, "", "", "", "", "", "", "",
                            metric.ambiguous, metric.rejected, status);
                        continue;
                    }

                    values.Sort();
                    double mean = values.Average();
                    double? deviation = values.Count > 1
                        ? Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Count - 1))
                        : (double?)null;
                    Row(summary, name, unit, values.Count, validFrames, mean,
                        Quantile(values, .5), Quantile(values, .95), Quantile(values, .99),
                        values[0], values[values.Count - 1], deviation, metric.ambiguous,
                        metric.rejected, status);
                }
            }

            File.WriteAllText(Path.Combine(folder, "notes.txt"),
                $"Schema: 2\nSource: {path}\nEditor version (not player version): {Application.unityVersion}\n" +
                $"Capture context (operator supplied): {_captureContext}\nFrame range: {first}..{last}\n" +
                $"Valid frames: {validFrames}\nMarker filter: {_filter}\n" +
                "Compare counters and their recorded metadata to the saved capture UI. " +
                "Counter summaries are unverified; conflicting values are omitted. " +
                "Recorded GPU frame time and GPU Frame Time are distinct metrics. Missing is not zero. " +
                "Marker sums are inclusive, may overlap, and are not GPU timings. " +
                "All available frames are included; no automatic warmup trimming. " +
                "CSV text is unmodified; import text columns as text in spreadsheets.\n");

            return (first, last, validFrames);
        }
    }
}