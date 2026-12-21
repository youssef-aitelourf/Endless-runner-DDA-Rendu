using UnityEngine;

namespace RunnerDDA
{
    /// <summary>
    /// Auto-scrolling camera: it moves forward by itself at the difficulty's scroll speed, whatever the
    /// player does. The player dies when the left edge of the screen reaches him. The logical screen
    /// width is fixed (so the rules do not depend on the window shape); the camera widens its vertical
    /// view on narrow windows to keep that width visible.
    /// </summary>
    public class CameraFollow : MonoBehaviour
    {
        public const float LogicalHalfWidth = 11.55f;   // 16:9 with the default orthographic size 6.5
        public Transform target;                        // kept for compatibility, not used for scrolling
        public float lead = 5f;                         // camera centre ahead of the start position
        public float y = 3.4f;

        Camera cam;
        float startScroll;

        /// <summary>World x of the camera centre.</summary>
        public float ScrollX { get; private set; }
        public float LeftEdge => ScrollX - LogicalHalfWidth;
        public float RightEdge => ScrollX + LogicalHalfWidth;
        /// <summary>How far the screen has scrolled since the run started.</summary>
        public float DistanceScrolled => ScrollX - startScroll;

        void Awake() { cam = GetComponent<Camera>(); }

        public void Snap()
        {
            ScrollX = PlayerController.StartX + lead;
            startScroll = ScrollX;
            Apply();
        }

        void LateUpdate()
        {
            var gm = GameManager.Instance;
            if (gm != null && gm.State == GameState.Playing)
                ScrollX += gm.Difficulty.Current.runSpeed * Time.deltaTime;
            Apply();
        }

        void Apply()
        {
            transform.position = new Vector3(ScrollX, y, -10f);
            if (cam != null && cam.aspect > 0.1f)
                cam.orthographicSize = Mathf.Max(6.5f, LogicalHalfWidth / cam.aspect);
        }
    }
}
