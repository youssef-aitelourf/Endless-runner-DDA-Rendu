using UnityEngine;

namespace RunnerDDA
{
    /// <summary>
    /// Thin input wrapper (legacy Input Manager) so gameplay code stays device-agnostic.
    /// The Bot* flags let the simulated player (Bot/BotPlayer) drive the game like a human.
    /// </summary>
    public static class GameInput
    {
        // Set by BotPlayer, valid for one frame (cleared by the bot at the start of its Update).
        public static bool BotJump, BotJumpHold, BotCrouch;
        /// <summary>Horizontal input of the bot in [-1, 1]; only used while <see cref="BotControl"/> is set.</summary>
        public static float BotHorizontal;
        public static bool BotControl;

        public static void ClearBot() { BotJump = BotJumpHold = BotCrouch = false; BotHorizontal = 0f; }

#if ENABLE_LEGACY_INPUT_MANAGER
        public static bool JumpPressed =>
            BotJump || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.UpArrow) ||
            Input.GetKeyDown(KeyCode.W) || Input.GetMouseButtonDown(0) ||
            (Input.touchCount > 0 && Input.GetTouch(0).phase == TouchPhase.Began);

        public static bool JumpHeld =>
            BotJumpHold || Input.GetKey(KeyCode.Space) || Input.GetKey(KeyCode.UpArrow) ||
            Input.GetKey(KeyCode.W) || Input.GetMouseButton(0) || Input.touchCount > 0;

        public static bool CrouchPressed =>
            BotCrouch || Input.GetKeyDown(KeyCode.S) || Input.GetKeyDown(KeyCode.DownArrow);

        /// <summary>-1 (left) .. +1 (right): A/D or the arrow keys.</summary>
        public static float Horizontal =>
            BotControl ? BotHorizontal
            : ((Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow) ? 1f : 0f) -
               (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow) ? 1f : 0f));

        public static bool RestartPressed =>
            Input.GetKeyDown(KeyCode.R) || Input.GetKeyDown(KeyCode.Return) || JumpPressed;

        public static bool ToggleModePressed => Input.GetKeyDown(KeyCode.F1);
        public static bool TogglePolicyPressed => Input.GetKeyDown(KeyCode.F2);
        public static bool MenuPressed => Input.GetKeyDown(KeyCode.Escape);
        public static bool Mode1Pressed => Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1);
        public static bool Mode2Pressed => Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2);
        public static bool Mode3Pressed => Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3);
#else
        public static bool JumpPressed => BotJump;
        public static bool JumpHeld => BotJumpHold;
        public static bool CrouchPressed => BotCrouch;
        public static float Horizontal => BotControl ? BotHorizontal : 0f;
        public static bool RestartPressed => BotJump;
        public static bool ToggleModePressed => false;
        public static bool TogglePolicyPressed => false;
        public static bool MenuPressed => false;
        public static bool Mode1Pressed => false;
        public static bool Mode2Pressed => false;
        public static bool Mode3Pressed => false;
#endif
    }
}
