using System.Windows.Controls.Primitives;
using System.Windows.Markup;
namespace MyStatus
{
    internal partial class Glass
    {
        const string ScrollStyle=@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
           xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>
          <Style.Triggers>
            <Trigger Property='Orientation' Value='Vertical'>
              <Setter Property='Width' Value='9'/>
              <Setter Property='Template'>
                <Setter.Value>
                  <ControlTemplate TargetType='ScrollBar'>
                    <Grid Background='Transparent' Margin='2,3,1,3'>
                      <Track Name='PART_Track' Orientation='Vertical' IsDirectionReversed='True'>
                        <Track.DecreaseRepeatButton>
                          <RepeatButton Command='{x:Static ScrollBar.PageUpCommand}' Opacity='0' Focusable='False'/>
                        </Track.DecreaseRepeatButton>
                        <Track.IncreaseRepeatButton>
                          <RepeatButton Command='{x:Static ScrollBar.PageDownCommand}' Opacity='0' Focusable='False'/>
                        </Track.IncreaseRepeatButton>
                        <Track.Thumb>
                          <Thumb>
                            <Thumb.Template><ControlTemplate TargetType='Thumb'>
                              <Border CornerRadius='3' Background='#70738192'/>
                            </ControlTemplate></Thumb.Template>
                          </Thumb>
                        </Track.Thumb>
                      </Track>
                    </Grid>
                  </ControlTemplate>
                </Setter.Value>
              </Setter>
            </Trigger>
          </Style.Triggers>
        </Style>";
        static readonly System.Windows.Style ThinBar=(System.Windows.Style)XamlReader.Parse(ScrollStyle);
        void InstallScrollBars(){Resources.Add(typeof(ScrollBar),ThinBar);}
    }
}
