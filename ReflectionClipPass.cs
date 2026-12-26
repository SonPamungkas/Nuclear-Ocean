using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
namespace NuclearOcean
{
    internal sealed class ReflectionClipPass
    {
        private sealed class MatrixPass : ScriptableRenderPass
        {
            private sealed class Data
            {
                public Matrix4x4 View;
                public Matrix4x4 Projection;
            }
            public Matrix4x4 View;
            public Matrix4x4 Projection;
            public MatrixPass(RenderPassEvent at) => renderPassEvent = at;
            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameContext)
            {
                using IUnsafeRenderGraphBuilder builder = renderGraph.AddUnsafePass<Data>("NO Reflection Clip Matrices", out Data data);
                data.View = View;
                data.Projection = Projection;
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (Data d, UnsafeGraphContext context) => context.cmd.SetViewProjectionMatrices(d.View, d.Projection));
            }
        }
        private sealed class DepthRedrawPass : ScriptableRenderPass
        {
            private static readonly ShaderTagId DepthOnlyTag = new ShaderTagId("DepthOnly");
            private sealed class Data
            {
                public RendererListHandle Mark;
                public RendererListHandle Redraw;
                public Matrix4x4 View;
                public Matrix4x4 Oblique;
                public Matrix4x4 Standard;
                public bool HasColor;
            }
            public Matrix4x4 View;
            public Matrix4x4 Oblique;
            public Matrix4x4 Standard;
            public DepthRedrawPass() => renderPassEvent = RenderPassEvent.BeforeRenderingTransparents - 1;
            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameContext)
            {
                UniversalResourceData resources = frameContext.Get<UniversalResourceData>();
                Record(renderGraph, frameContext, resources.activeDepthTexture, TextureHandle.nullHandle);
                TextureHandle copy = resources.cameraDepthTexture;
                if (!copy.IsValid() || copy.Equals(resources.activeDepthTexture)) return;
                if (renderGraph.GetTextureDesc(copy).colorFormat == GraphicsFormat.None)
                {
                    Record(renderGraph, frameContext, copy, TextureHandle.nullHandle);
                }
                else
                {
                    Record(renderGraph, frameContext, resources.activeDepthTexture, copy);
                }
            }
            private void Record(RenderGraph renderGraph, ContextContainer frameContext, TextureHandle depth, TextureHandle color)
            {
                UniversalRenderingData rendering = frameContext.Get<UniversalRenderingData>();
                UniversalCameraData camera = frameContext.Get<UniversalCameraData>();
                UniversalLightData light = frameContext.Get<UniversalLightData>();
                using IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass<Data>("NO Reflection Depth", out Data data);
                DrawingSettings draw = RenderingUtils.CreateDrawingSettings(DepthOnlyTag, rendering, camera, light, SortingCriteria.CommonOpaque);
                data.Mark = CreateList(renderGraph, rendering, draw, CompareFunction.Always, StencilOp.Replace);
                data.Redraw = CreateList(renderGraph, rendering, draw, CompareFunction.Equal, StencilOp.Keep);
                data.View = View;
                data.Oblique = Oblique;
                data.Standard = Standard;
                data.HasColor = color.IsValid();
                builder.UseRendererList(in data.Mark);
                builder.UseRendererList(in data.Redraw);
                builder.UseAllGlobalTextures(true);
                if (data.HasColor) builder.SetRenderAttachment(color, 0, AccessFlags.Write);
                builder.SetRenderAttachmentDepth(depth, AccessFlags.Write);
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (Data d, RasterGraphContext context) =>
                {
                    float far = SystemInfo.usesReversedZBuffer ? 0f : 1f;
                    Color farColor = new Color(far, far, far, far);
                    RTClearFlags colorFlag = d.HasColor ? RTClearFlags.Color : RTClearFlags.None;
                    context.cmd.ClearRenderTarget(RTClearFlags.Depth | RTClearFlags.Stencil | colorFlag, farColor, 1f, 0);
                    context.cmd.SetViewProjectionMatrices(d.View, d.Oblique);
                    context.cmd.DrawRendererList(d.Mark);
                    context.cmd.ClearRenderTarget(RTClearFlags.Depth | colorFlag, farColor, 1f, 0);
                    context.cmd.SetViewProjectionMatrices(d.View, d.Standard);
                    context.cmd.DrawRendererList(d.Redraw);
                });
            }
            private static RendererListHandle CreateList(RenderGraph renderGraph, UniversalRenderingData rendering, DrawingSettings draw,
                CompareFunction compare, StencilOp pass)
            {
                RenderStateBlock state = new RenderStateBlock(RenderStateMask.Stencil)
                {
                    stencilReference = 1,
                    stencilState = new StencilState(true, 255, 255, compare, pass)
                };
                using NativeArray<RenderStateBlock> blocks = new NativeArray<RenderStateBlock>(new[] { state }, Allocator.Temp);
                using NativeArray<ShaderTagId> tags = new NativeArray<ShaderTagId>(new[] { ShaderTagId.none }, Allocator.Temp);
                RendererListParams list = new RendererListParams(rendering.cullResults, draw, new FilteringSettings(RenderQueueRange.opaque))
                {
                    stateBlocks = blocks,
                    tagValues = tags,
                    isPassTagName = false
                };
                return renderGraph.CreateRendererList(in list);
            }
        }
        private readonly MatrixPass _clipPrepass = new MatrixPass(RenderPassEvent.BeforeRenderingPrePasses);
        private readonly MatrixPass _clipOpaques = new MatrixPass(RenderPassEvent.BeforeRenderingOpaques);
        private readonly MatrixPass _restore = new MatrixPass(RenderPassEvent.BeforeRenderingSkybox);
        private readonly DepthRedrawPass _depth = new DepthRedrawPass();
        internal void Enqueue(Camera cam, Matrix4x4 obliqueProjection)
        {
            Matrix4x4 view = cam.worldToCameraMatrix;
            _clipPrepass.View = _clipOpaques.View = _restore.View = view;
            _clipPrepass.Projection = _clipOpaques.Projection = obliqueProjection;
            _restore.Projection = cam.projectionMatrix;
            _depth.View = view;
            _depth.Oblique = obliqueProjection;
            _depth.Standard = cam.projectionMatrix;
            ScriptableRenderer renderer = cam.GetUniversalAdditionalCameraData().scriptableRenderer;
            renderer.EnqueuePass(_clipPrepass);
            renderer.EnqueuePass(_clipOpaques);
            renderer.EnqueuePass(_restore);
            renderer.EnqueuePass(_depth);
        }
    }
}