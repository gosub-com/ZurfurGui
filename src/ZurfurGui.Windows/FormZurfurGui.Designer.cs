using SkiaSharp.Views.Desktop;

namespace ZurfurGui.Windows;

partial class FormZurfurGui
{
    private System.ComponentModel.IContainer components = null!;

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            components?.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        skiaMain = new SKGLControl();
        labelInfo = new Label();
        SuspendLayout();
        // 
        // skiaMain
        // 
        skiaMain.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        skiaMain.API = OpenTK.Windowing.Common.ContextAPI.OpenGL;
        skiaMain.APIVersion = new Version(3, 3, 0, 0);
        skiaMain.Flags = OpenTK.Windowing.Common.ContextFlags.Default;
        skiaMain.IsEventDriven = true;
        skiaMain.Location = new Point(17, 20);
        skiaMain.Margin = new Padding(4, 5, 4, 5);
        skiaMain.Name = "skiaMain";
        skiaMain.Profile = OpenTK.Windowing.Common.ContextProfile.Core;
        skiaMain.SharedContext = null;
        skiaMain.Size = new Size(1363, 1002);
        skiaMain.TabIndex = 1;
        skiaMain.MouseWheel += SkiaMain_MouseWheel;
        // 
        // labelInfo
        // 
        labelInfo.AutoSize = true;
        labelInfo.Font = new Font("Segoe UI", 16F);
        labelInfo.ImageAlign = ContentAlignment.MiddleRight;
        labelInfo.Location = new Point(30, 37);
        labelInfo.Margin = new Padding(4, 0, 4, 0);
        labelInfo.Name = "labelInfo";
        labelInfo.Size = new Size(308, 45);
        labelInfo.TabIndex = 2;
        labelInfo.Text = "Magnification: 100%";
        labelInfo.TextAlign = ContentAlignment.MiddleLeft;
        // 
        // FormZurfurGui
        // 
        AutoScaleDimensions = new SizeF(10F, 25F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(1397, 1042);
        Controls.Add(labelInfo);
        Controls.Add(skiaMain);
        Margin = new Padding(4, 5, 4, 5);
        MaximizeBox = false;
        MinimizeBox = false;
        Name = "FormZurfurGui";
        Text = "Zurfur Gui (Skia)";
        ResumeLayout(false);
        PerformLayout();
    }

    private SKGLControl skiaMain;
    private Label labelInfo;
}
