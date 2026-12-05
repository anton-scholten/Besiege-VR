using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Besiege outlines the block under the mouse (and the selected ones) with cakeslice's
    /// OutlineEffect: in LateUpdate its own camera, a child of the main camera, draws the
    /// outlined renderers into a buffer from the main camera's view, and the main camera's
    /// OnRenderImage traces the edges of that buffer over its picture. In the headset the buffer
    /// was the game camera's, or empty: LateUpdate leaves out every renderer outside the main
    /// camera's culling mask, which the world pointer has at 0 then. So the hovered block of the
    /// key mapper and the tuning tool showed no outline in the eyes.
    ///
    /// For each eye, with the pointer released, the effect's LateUpdate is run again with that
    /// eye's buffers in place, rebuilding its command buffer into them; its outline camera then
    /// renders from the eye's pose and projection, and the effect's textures are that eye's
    /// while the main camera renders it. The game's own buffers are put back after each eye.
    /// </summary>
    public class VrOutline
    {
        cakeslice.OutlineEffect effect;
        RenderTexture[] buffer = new RenderTexture[2];
        RenderTexture[] extra = new RenderTexture[2];
        RenderTexture savedBuffer, savedExtra;
        // The effect's command buffer, taken out between eye renders (Park).
        cakeslice.OutlineEffect parkedOn;
        object parked;
        static readonly System.Reflection.FieldInfo commandBuffer = typeof(cakeslice.OutlineEffect).GetField(
            "commandBuffer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        /// <summary>The effect on this camera, if it outlines anything now.</summary>
        static cakeslice.OutlineEffect On(Camera c)
        {
            cakeslice.OutlineEffect fx = c.GetComponent<cakeslice.OutlineEffect>();
            if (fx == null || !fx.enabled || fx.outlineCamera == null || fx.sourceCamera != c) return null;
            return fx;
        }

        /// <summary>Called once before the frame's eyes, after the pointer is released.</summary>
        public void BeginEyes()
        {
        }

        /// <summary>Called for each camera of the eye, after it is posed and given the eye's
        /// projection, just before it renders.</summary>
        /// <remarks>The effect's LateUpdate makes a new pair of buffers whenever the camera's pixel
        /// size differs from its buffer's, and never frees the old pair. Run at the eye's size with
        /// the game's own pair in place, it made two each frame here and two more in the game's own
        /// LateUpdate, at the other size: memory ran out within a minute of loading a machine
        /// ("Using memoryadresses from more that 16GB"). So the eye's own pair, already at the
        /// camera's pixel size, is in place for the call, and the game's pair is never resized by
        /// us. The call also aims the effect's command buffer at the eye's buffer.</remarks>
        public void Before(Camera c, int eye, RenderTexture target)
        {
            effect = null;
            cakeslice.OutlineEffect fx = On(c);
            if (fx == null) return;
            Unpark();
            savedBuffer = fx.renderTexture;
            savedExtra = fx.extraRenderTexture;
            try
            {
                int w = c.pixelWidth, h = c.pixelHeight;
                if (w <= 0 || h <= 0) return;
                if (buffer[eye] == null || buffer[eye].width != w || buffer[eye].height != h)
                {
                    Free(eye);
                    buffer[eye] = new RenderTexture(w, h, 16, RenderTextureFormat.Default);
                    extra[eye] = new RenderTexture(w, h, 16, RenderTextureFormat.Default);
                }
                fx.renderTexture = buffer[eye];
                fx.extraRenderTexture = extra[eye];

                Camera oc = fx.outlineCamera;
                Transform ot = oc.transform;
                Vector3 pos = ot.position;
                Quaternion rot = ot.rotation;
                effect = fx;
                // Rebuilds the command buffer with the camera's own mask, into the eye's buffer
                // (and renders it once from the copied pose, which the render below replaces).
                fx.LateUpdate();
                ot.position = c.transform.position;
                ot.rotation = c.transform.rotation;
                oc.fieldOfView = c.fieldOfView;
                oc.aspect = c.aspect;
                oc.nearClipPlane = c.nearClipPlane;
                oc.farClipPlane = c.farClipPlane;
                oc.projectionMatrix = c.projectionMatrix;
                oc.targetTexture = buffer[eye];
                oc.Render();
                oc.targetTexture = savedBuffer;
                oc.ResetProjectionMatrix();
                oc.ResetAspect();
                ot.position = pos;
                ot.rotation = rot;
            }
            catch (System.Exception ex)
            {
                VrLog.Warn("outline for the eye failed: " + ex.Message);
                fx.renderTexture = savedBuffer;
                fx.extraRenderTexture = savedExtra;
                effect = null;
            }
        }

        /// <summary>Called after the camera rendered the eye.</summary>
        public void After()
        {
            if (effect == null) return;
            if (effect.outlineCamera != null) effect.outlineCamera.targetTexture = savedBuffer;
            effect.renderTexture = savedBuffer;
            effect.extraRenderTexture = savedExtra;
            Park(effect);
            effect = null;
            savedBuffer = null;
            savedExtra = null;
        }

        /// <summary>Takes the effect's command buffer out until the next eye: its LateUpdate then
        /// returns at once. The world cameras' viewport is empty while VR runs (VrPanel), so the
        /// game's own LateUpdate rendered into buffers of size 0 and Unity logged
        /// "RenderTexture.Create failed" twice a frame.</summary>
        void Park(cakeslice.OutlineEffect fx)
        {
            if (commandBuffer == null || parkedOn != null) return;
            object cb = commandBuffer.GetValue(fx);
            if (cb == null) return;
            commandBuffer.SetValue(fx, null);
            parkedOn = fx;
            parked = cb;
        }

        void Unpark()
        {
            if (parkedOn != null && parked != null) commandBuffer.SetValue(parkedOn, parked);
            parkedOn = null;
            parked = null;
        }

        void Free(int eye)
        {
            if (buffer[eye] != null) Object.Destroy(buffer[eye]);
            if (extra[eye] != null) Object.Destroy(extra[eye]);
            buffer[eye] = null;
            extra[eye] = null;
        }

        /// <summary>VR stops: the buffers go.</summary>
        public void Dispose()
        {
            Unpark();
            Free(0);
            Free(1);
        }
    }
}
