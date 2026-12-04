using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using RamaEdit.Core;

namespace RamaEdit.Windows;

internal static class SolidViewSmoke
{
    internal static async Task Run(Action<bool, string> check, Action<FrameworkElement, string> shot)
    {
        var scene = new MillingScene3D();
        var background = Color.FromRgb(20, 30, 40);
        var surface = new Grid { Background = new SolidColorBrush(background) }; surface.Children.Add(scene.Viewport);
        var window = new Window { Width = 680, Height = 480, Content = surface, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        window.Show();
        try
        {
            var setup = new MillingSetup { ShowStock = true, Stock = new() { MinX = -40, MinY = -30, MinZ = -20, SizeX = 80, SizeY = 60, SizeZ = 20, Resolution = 80 }, Tools = [new() { Number = 1, Diameter = 20, Length = 60 }] };
            var untouched = new MillingStockSimulator(setup).Simulate(new SimulationResult(), 0);
            var hiddenPath = new SimulationResult();
            hiddenPath.Segments.Add(new(new(-25, 0, -10), new(25, 0, -10), false, 1, "G54", null) { ToolNumber = 1 });
            hiddenPath.Steps.Add(new("motion", 1, "G54", null, null, new(25, 0, -10), 1) { ToolNumber = 1 });
            async Task Frame()
            {
                await scene.WaitForSceneAsync();
                scene.SetCamera(45, 35, 1, new Vector(), scene.Viewport.RenderSize);
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            }
            byte[] Pixels()
            {
                int width = (int)Math.Ceiling(surface.ActualWidth), height = (int)Math.Ceiling(surface.ActualHeight);
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(surface);
                var pixels = new byte[width * height * 4]; bitmap.CopyPixels(pixels, width * 4, 0); return pixels;
            }
            int MaterialPixels(byte[] pixels)
            {
                int count = 0;
                for (int i = 0; i < pixels.Length; i += 4) if (Math.Abs(pixels[i] - background.B) + Math.Abs(pixels[i + 1] - background.G) + Math.Abs(pixels[i + 2] - background.R) > 18) count++;
                return count;
            }
            scene.UpdateScene(hiddenPath, setup, untouched, 1, false, false, false); await Frame();
            var plain = Pixels(); check(MaterialPixels(plain) > 12000, "Solido 3D: grezzo opaco realmente disegnato su un'area visibile");
            int builds = scene.StockMeshBuildCount;
            scene.UpdateScene(hiddenPath, setup, untouched, 1, true, false, false); await Frame();
            var withBuriedLine = Pixels(); int different = 0;
            for (int i = 0; i < plain.Length; i += 4) if (Math.Abs(plain[i] - withBuriedLine[i]) + Math.Abs(plain[i + 1] - withBuriedLine[i + 1]) + Math.Abs(plain[i + 2] - withBuriedLine[i + 2]) > 6) different++;
            check(different <= 12 && scene.StockMeshBuildCount == builds, $"Occlusione reale: il percorso dentro il grezzo non compare attraverso le superfici ({different} pixel differenti)");
            check(AllOpaque(scene.Viewport), "Materiali di grezzo e percorso completamente opachi, senza effetto trasparente");
            shot(surface, "solido-occlusione-percorso-interno");
            scene.SetCamera(225, 35, 1, new Vector(), scene.Viewport.RenderSize);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            check(MaterialPixels(Pixels()) > 12000, "Rotazione sul lato opposto: pareti esterne presenti e visibili");
            scene.SetCamera(225, -40, 1, new Vector(), scene.Viewport.RenderSize);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            check(MaterialPixels(Pixels()) > 12000 && scene.StockMeshBuildCount == builds, "Vista dal basso: fondo solido presente senza ricostruire il materiale");
            shot(surface, "solido-vista-inferiore");

            var bore = new SimulationResult(); bore.Segments.Add(new(new(0, 0, 5), new(0, 0, -25), false, 1, "G54", null) { ToolNumber = 1 });
            var drilled = new MillingStockSimulator(setup).Simulate(bore, 1);
            scene.UpdateScene(bore, setup, drilled, 1, false, false, false); await scene.WaitForSceneAsync();
            foreach (double elevation in new[] { 85d, -85d })
            {
                scene.SetCamera(45, elevation, 1, new Vector(), scene.Viewport.RenderSize);
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                Point point = scene.Project(new Point3(0, 0, -10));
                int x = Math.Clamp((int)Math.Round(point.X), 0, (int)surface.ActualWidth - 1), y = Math.Clamp((int)Math.Round(point.Y), 0, (int)surface.ActualHeight - 1);
                var pixels = Pixels(); int offset = (y * (int)Math.Ceiling(surface.ActualWidth) + x) * 4;
                check(Math.Abs(pixels[offset] - background.B) + Math.Abs(pixels[offset + 1] - background.G) + Math.Abs(pixels[offset + 2] - background.R) <= 12, "Foro passante aperto anche sul fondo nella vista " + (elevation > 0 ? "superiore" : "inferiore"));
                shot(surface, elevation > 0 ? "solido-foro-passante-alto" : "solido-foro-passante-basso");
            }
            var oldPath = new SimulationResult();
            for (int i = 0; i < 20000; i++) oldPath.Segments.Add(new(new(-20, i % 2, 5), new(20, (i + 1) % 2, 5), false, i + 1, "G54", null));
            var freshPath = new SimulationResult(); freshPath.Segments.Add(new(new(-20, 0, 5), new(20, 0, 5), false, 1, "G54", null));
            scene.UpdateScene(oldPath, setup, untouched, oldPath.Segments.Count, true, false, false);
            scene.UpdateScene(freshPath, setup, untouched, 1, false, false, false);
            scene.UpdateScene(freshPath, setup, untouched, 1, true, false, false);
            await Frame(); var visiblePath = Pixels();
            scene.UpdateScene(freshPath, setup, untouched, 1, false, false, false);
            await Frame(); var noPath = Pixels(); int visibleDifference = 0;
            for (int i = 0; i < noPath.Length; i += 4) if (Math.Abs(noPath[i] - visiblePath[i]) + Math.Abs(noPath[i + 1] - visiblePath[i + 1]) + Math.Abs(noPath[i + 2] - visiblePath[i + 2]) > 6) visibleDifference++;
            check(visibleDifference > 10, "Riattivazione rapida del percorso dopo cambio programma: il nuovo tracciato visibile non rimane vuoto");
        }
        finally { scene.CancelPending(); window.Close(); }
    }
    static bool AllOpaque(System.Windows.Controls.Viewport3D viewport)
    {
        bool Material(Material? material) => material switch
        {
            null => true,
            MaterialGroup group => group.Children.All(Material),
            DiffuseMaterial diffuse => diffuse.Brush is SolidColorBrush brush && brush.Color.A == 255 && brush.Opacity == 1,
            SpecularMaterial specular => specular.Brush is SolidColorBrush brush && brush.Color.A == 255 && brush.Opacity == 1,
            EmissiveMaterial emissive => emissive.Brush is SolidColorBrush brush && brush.Color.A == 255 && brush.Opacity == 1,
            _ => false
        };
        bool Model(Model3D? model) => model switch { null => true, Model3DGroup group => group.Children.All(Model), GeometryModel3D geometry => Material(geometry.Material) && Material(geometry.BackMaterial), _ => true };
        return viewport.Opacity == 1 && viewport.Children.OfType<ModelVisual3D>().All(visual => Model(visual.Content));
    }
}
