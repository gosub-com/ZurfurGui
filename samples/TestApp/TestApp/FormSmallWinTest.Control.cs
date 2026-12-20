using ZurfurGui;
using ZurfurGui.Controls;

namespace TestApp;

public partial class FormSmallWinTest
{
    public FormSmallWinTest()
    {
        InitializeControl();

        bigButton.ClickSync(BigButton_Click);

        buttonVisibilityTest.ClickSync(() =>
        {
            textVisibilityTest.View.IsVisible = !textVisibilityTest.View.IsVisible;
        });

    }

    void BigButton_Click()
    {

    }


}
