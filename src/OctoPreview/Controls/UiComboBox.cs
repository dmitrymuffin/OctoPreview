using System.Windows;
using System.Windows.Markup;

namespace OctoPreview.Controls;

/// <summary>
/// The drop-down, for every one in the tool.
///
/// The stock ComboBox is a white slab with a white list under it - on this dark
/// window the loudest thing on any page, and the first thing anyone pointed at
/// to say the tool looked twenty years old. This one is a field like the text
/// fields: a dark face, a hairline edge that lights on hover and turns amber
/// while the list is open, and a dark list whose chosen item is amber.
///
/// Written as XAML and parsed once: a ComboBox template is a toggle, a
/// presenter and a popup bound to each other, and in code that is three times
/// the length and harder to read.
/// </summary>
public static partial class Ui
{
    private const string ComboXaml = """
        <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Style x:Key="combo" TargetType="ComboBox">
            <Setter Property="Foreground" Value="#DEE1E7"/>
            <Setter Property="FontSize" Value="12"/>
            <Setter Property="MinHeight" Value="26"/>
            <Setter Property="SnapsToDevicePixels" Value="True"/>
            <Setter Property="ScrollViewer.HorizontalScrollBarVisibility" Value="Disabled"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="ComboBox">
                  <Grid>
                    <ToggleButton Focusable="False" ClickMode="Press"
                                  IsChecked="{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}">
                      <ToggleButton.Template>
                        <ControlTemplate TargetType="ToggleButton">
                          <Border x:Name="face" Background="#282B33" BorderBrush="#3E434D" BorderThickness="1" CornerRadius="4">
                            <Path HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,1,9,0"
                                  Data="M0,0 L4,4 L8,0" Stroke="#9AA1AD" StrokeThickness="1.4"/>
                          </Border>
                          <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                              <Setter TargetName="face" Property="Background" Value="#30343D"/>
                              <Setter TargetName="face" Property="BorderBrush" Value="#58606C"/>
                            </Trigger>
                            <Trigger Property="IsChecked" Value="True">
                              <Setter TargetName="face" Property="BorderBrush" Value="#D29A62"/>
                            </Trigger>
                          </ControlTemplate.Triggers>
                        </ControlTemplate>
                      </ToggleButton.Template>
                    </ToggleButton>
                    <ContentPresenter IsHitTestVisible="False" Margin="9,3,26,3"
                                      HorizontalAlignment="Left" VerticalAlignment="Center"
                                      Content="{TemplateBinding SelectionBoxItem}"
                                      ContentTemplate="{TemplateBinding SelectionBoxItemTemplate}"
                                      ContentStringFormat="{TemplateBinding SelectionBoxItemStringFormat}"/>
                    <Popup x:Name="PART_Popup" Placement="Bottom" AllowsTransparency="True" Focusable="False"
                           PopupAnimation="Fade" IsOpen="{TemplateBinding IsDropDownOpen}">
                      <Border Background="#20232A" BorderBrush="#3E434D" BorderThickness="1" CornerRadius="4" Margin="0,3,0,0"
                              MinWidth="{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}"
                              MaxHeight="{TemplateBinding MaxDropDownHeight}">
                        <ScrollViewer SnapsToDevicePixels="True">
                          <ItemsPresenter Margin="0,4" KeyboardNavigation.DirectionalNavigation="Contained"/>
                        </ScrollViewer>
                      </Border>
                    </Popup>
                  </Grid>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsEnabled" Value="False">
                      <Setter Property="Opacity" Value="0.5"/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>
          <Style x:Key="comboItem" TargetType="ComboBoxItem">
            <Setter Property="Foreground" Value="#DEE1E7"/>
            <Setter Property="Padding" Value="9,5"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="ComboBoxItem">
                  <Border x:Name="row" Background="Transparent" Padding="{TemplateBinding Padding}" Margin="4,0" CornerRadius="3">
                    <ContentPresenter/>
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsHighlighted" Value="True">
                      <Setter TargetName="row" Property="Background" Value="#30343D"/>
                    </Trigger>
                    <Trigger Property="IsSelected" Value="True">
                      <Setter Property="Foreground" Value="#D29A62"/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>
        </ResourceDictionary>
        """;

    private static ResourceDictionary? _combo;

    private static ResourceDictionary Combo => _combo ??= (ResourceDictionary)XamlReader.Parse(ComboXaml.Replace("#D29A62", Hex(AccentColour)));

    /// <summary>The drop-down's face. Set application-wide, so lists inside pop-ups get it too.</summary>
    public static Style ComboBoxStyle() => (Style)Combo["combo"];

    /// <summary>An item in the drop-down's list.</summary>
    public static Style ComboBoxItemStyle() => (Style)Combo["comboItem"];
}
