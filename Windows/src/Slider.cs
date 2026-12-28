using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
namespace MyStatus
{
    internal partial class Glass
    {
        const string SliderStyle = @"
<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Slider'>
  <ControlTemplate.Resources>
    <ControlTemplate x:Key='Rail' TargetType='RepeatButton'>
      <Border Height='4' VerticalAlignment='Center' CornerRadius='2' Background='{TemplateBinding Background}' />
    </ControlTemplate>
  </ControlTemplate.Resources>
  <Grid Background='Transparent'>
    <Track x:Name='PART_Track' Orientation='Horizontal'>
      <Track.DecreaseRepeatButton>
        <RepeatButton Template='{StaticResource Rail}' Background='{TemplateBinding Foreground}'
                      Command='Slider.DecreaseLarge' Focusable='False'/>
      </Track.DecreaseRepeatButton>
      <Track.IncreaseRepeatButton>
        <RepeatButton Template='{StaticResource Rail}' Background='{TemplateBinding Background}'
                      Command='Slider.IncreaseLarge' Focusable='False'/>
      </Track.IncreaseRepeatButton>
      <Track.Thumb>
        <Thumb Height='16' Width='16' Background='{TemplateBinding Foreground}'>
          <Thumb.Template>
            <ControlTemplate TargetType='Thumb'>
              <Ellipse Fill='{TemplateBinding Background}' Stroke='White' StrokeThickness='2'/>
            </ControlTemplate>
          </Thumb.Template>
        </Thumb>
      </Track.Thumb>
    </Track>
  </Grid>
</ControlTemplate>";
        static readonly ControlTemplate TintTemplate=(ControlTemplate)XamlReader.Parse(SliderStyle);
        protected void StyleSlider(Slider slider)
        {
            slider.Height=26; slider.Cursor=Cursors.Hand;
            slider.Foreground=P.Blue; slider.Background=P.Track;
            slider.Template=TintTemplate;
        }
    }
}
