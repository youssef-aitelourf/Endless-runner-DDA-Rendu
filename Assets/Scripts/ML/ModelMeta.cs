using System;

namespace RunnerDDA
{
    // Mirrors Resources/Models/model_meta.json written by ml/export_onnx.py (read with JsonUtility).

    [Serializable] public class ParityCase { public float[] features; public float expected; }

    [Serializable] public class FailureFills { public float prev_reaction6; public float prev_lead_std10; }

    [Serializable]
    public class ModelInfo
    {
        public string file;
        public string[] features;       // feature order expected by the ONNX graph
        public float threshold;         // decision threshold chosen on validation (failure model)
        public FailureFills fills;      // values for missing features (failure model)
        public ParityCase[] parity;     // (features -> expected probability) pairs for the parity test
    }

    [Serializable] public class ModelSet { public ModelInfo failure; public ModelInfo acceptance; public ModelInfo risk; }

    [Serializable] public class ItemFills { public float pre_last_run_s; public float pre_success_rate; public float pre_avg_reaction; }

    [Serializable]
    public class ModelMeta
    {
        public ModelSet models;
        public ItemFills item_fills;
        public float target_risk;       // death risk the item policy tries to keep (flow target)
    }
}
