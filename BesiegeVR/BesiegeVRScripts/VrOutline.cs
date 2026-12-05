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
    /// Before the eyes render, with the pointer released, the effect's LateUpdate is run once
    /// more to rebuild its command buffer; for each eye its outline camera renders into a buffer
    /// of the eye's size from the eye's pose and projection, and the effect's textures are that
    /// eye's while the main camera renders it. Put back after each eye.
    /// </summary>
    public class VrOutline
    {
        cakeslice.OutlineEffect effect;
        RenderTexture[] buffer = new RenderTexture[2];
        RenderTexture[] extra = new RenderTexture[2];
        RenderTexture savedBuffer, savedExtra;
        bool rebuilt;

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
            rebuilt = false;
        }

        /// <summary>Called for each camera of the eye, after it is posed and given the eye's
        /// projection, just before it renders.</summary>
        public void Before(Camera c, int eye, RenderTexture target)
        {
            effect = null;
            cakeslice.OutlineEffect fx = On(c);
            if (fx == null) return;
            try
            {
                if (!rebuilt)
                {
                    // Rebuilds the command buffer with the camera's own mask; renders into the
                    // game's buffer once more, harmless. The camera holds the eye's target now, so
                    // its own buffer is put back first, or the effect remade it at the eye's size.
                    RenderTexture t = c.targetTexture;
                    c.targetTexture = null;
                    fx.LateUpdate();
                    c.targetTexture = t;
                    rebuilt = true;
                }
                if (buffer[eye] == null || buffer[eye].width != target.width || buffer[eye].height != target.height)
                {
                    Free(eye);
                    buffer[eye] = new RenderTexture(target.width, target.height, 16, RenderTextureFormat.Default);
                    extra[eye] = new RenderTexture(target.width, target.height, 16, RenderTextureFormat.Default);
                }
                savedBuffer = fx.renderTexture;
                savedExtra = fx.extraRenderTexture;
                fx.renderTexture = buffer[eye];
                fx.extraRenderTexture = extra[eye];

                Camera oc = fx.outlineCamera;
                Transform ot = oc.transform;
                Vector3 pos = ot.position;
                Quaternion rot = ot.rotation;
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
                effect = fx;
            }
            catch (System.Exception ex)
            {
                VrLog.Warn("outline for the eye failed: " + ex.Message);
                if (savedBuffer != null) fx.renderTexture = savedBuffer;
                if (savedExtra != null) fx.extraRenderTexture = savedExtra;
            }
        }

        /// <summary>Called after the camera rendered the eye.</summary>
        public void After()
        {
            if (effect == null) return;
            effect.renderTexture = savedBuffer;
            effect.extraRenderTexture = savedExtra;
            effect = null;
            savedBuffer = null;
            savedExtra = null;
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
            Free(0);
            Free(1);
        }
    }
}
