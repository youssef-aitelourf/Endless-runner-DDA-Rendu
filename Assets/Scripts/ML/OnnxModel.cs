using System;
using System.Diagnostics;
using Unity.InferenceEngine;
using UnityEngine;

namespace RunnerDDA
{
    /// <summary>
    /// A small ONNX model (MLP) run locally on the CPU with Unity's Inference Engine. The graph
    /// takes the raw feature vector and returns a probability. Every call is timed so the impact
    /// on the frame rate can be measured.
    /// </summary>
    public sealed class OnnxModel : IDisposable
    {
        readonly Worker worker;
        readonly int featureCount;

        public string Name { get; }
        public int Calls { get; private set; }
        public double TotalMs { get; private set; }
        public double MaxMs { get; private set; }
        public double AverageMs => Calls == 0 ? 0.0 : TotalMs / Calls;

        OnnxModel(string name, Worker worker, int featureCount)
        {
            Name = name;
            this.worker = worker;
            this.featureCount = featureCount;
        }

        /// <summary>Loads Resources/Models/&lt;file&gt;.onnx, or returns null if it is missing.</summary>
        public static OnnxModel Load(ModelInfo info)
        {
            if (info == null || string.IsNullOrEmpty(info.file)) return null;
            var asset = Resources.Load<ModelAsset>("Models/" + info.file);
            if (asset == null)
            {
                UnityEngine.Debug.LogWarning("[ML] model asset not found: Models/" + info.file);
                return null;
            }
            var model = ModelLoader.Load(asset);
            var worker = new Worker(model, BackendType.CPU);
            var m = new OnnxModel(info.file, worker, info.features.Length);
            m.Predict(new float[info.features.Length], 1);   // warm-up: the first run initialises backend buffers
            m.ResetStats();
            return m;
        }

        void ResetStats() { Calls = 0; TotalMs = 0; MaxMs = 0; }

        /// <summary>Runs the model on <paramref name="batch"/> rows (row-major) and returns one probability per row.</summary>
        public float[] Predict(float[] rows, int batch)
        {
            long t0 = Stopwatch.GetTimestamp();
            float[] result;
            using (var input = new Tensor<float>(new TensorShape(batch, featureCount), rows))
            {
                worker.Schedule(input);
                var output = (Tensor<float>)worker.PeekOutput();
                using (var cpu = output.ReadbackAndClone())
                    result = cpu.DownloadToArray();
            }
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            Calls++;
            TotalMs += ms;
            if (ms > MaxMs) MaxMs = ms;
            return result;
        }

        public void Dispose() { worker?.Dispose(); }
    }
}
