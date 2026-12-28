using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace OctoPreview.Controls;

/// <summary>
/// The small choosers that replace the bare tick boxes and round buttons: a
/// chip that is on or off, a row of segments one of which is lit, and a choice
/// that says what it means on a line under its name. They are still a CheckBox
/// and RadioButtons underneath - same events, same automation, same tests -
/// only drawn as the rest of the tool is.
/// </summary>
public static partial class Ui
{
    private const string ChipXaml = @"
<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ToggleButton'>
  <Border x:Name='Edge' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
          BorderThickness='1' CornerRadius='12' Padding='{TemplateBinding Padding}' SnapsToDevicePixels='True'>
    <StackPanel Orientation='Horizontal' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'>
      <TextBlock x:Name='Tick' Text='&#xE73E;' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' FontSize='10'
                 Margin='0,0,6,0' VerticalAlignment='Center' Visibility='Collapsed' Foreground='{TemplateBinding BorderBrush}'/>
      <ContentPresenter VerticalAlignment='Center' RecognizesAccessKey='False'/>
    </StackPanel>
  </Border>
  <ControlTemplate.Triggers>
    <Trigger Property='IsChecked' Value='True'>
      <Setter TargetName='Tick' Property='Visibility' Value='Visible'/>
    </Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>";

    private const string SegmentXaml = @"
<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ToggleButton'>
  <Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
          BorderThickness='1' CornerRadius='5' Padding='{TemplateBinding Padding}' SnapsToDevicePixels='True'>
    <ContentPresenter VerticalAlignment='Center' HorizontalAlignment='Center' RecognizesAccessKey='False'/>
  </Border>
</ControlTemplate>";

    private const string TickXaml = @"
<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ToggleButton'>
  <DockPanel Background='Transparent' LastChildFill='True'>
    <Border x:Name='Box' DockPanel.Dock='Left' Width='16' Height='16' CornerRadius='4' BorderThickness='1.5'
            BorderBrush='#5A606C' Background='Transparent' VerticalAlignment='Center' Margin='0,0,8,0' SnapsToDevicePixels='True'>
      <TextBlock x:Name='Mark' Text='&#xE73E;' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' FontSize='10' FontWeight='Bold'
                 Foreground='#2A1A00' HorizontalAlignment='Center' VerticalAlignment='Center' Visibility='Collapsed'/>
    </Border>
    <ContentPresenter VerticalAlignment='Center' RecognizesAccessKey='False'/>
  </DockPanel>
  <ControlTemplate.Triggers>
    <Trigger Property='IsMouseOver' Value='True'>
      <Setter TargetName='Box' Property='BorderBrush' Value='#99A1AE'/>
    </Trigger>
    <Trigger Property='IsChecked' Value='True'>
      <Setter TargetName='Box' Property='Background' Value='#D29A62'/>
      <Setter TargetName='Box' Property='BorderBrush' Value='#D29A62'/>
      <Setter TargetName='Mark' Property='Visibility' Value='Visible'/>
    </Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>";

    private const string ChipButtonXaml = @"
<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
  <Border x:Name='Edge' Background='Transparent' BorderBrush='#3A3E47' BorderThickness='1' CornerRadius='12'
          Padding='{TemplateBinding Padding}' SnapsToDevicePixels='True'>
    <ContentPresenter VerticalAlignment='Center' HorizontalAlignment='Center' RecognizesAccessKey='False'/>
  </Border>
  <ControlTemplate.Triggers>
    <Trigger Property='IsMouseOver' Value='True'>
      <Setter TargetName='Edge' Property='BorderBrush' Value='#99A1AE'/>
      <Setter TargetName='Edge' Property='Background' Value='#14FFFFFF'/>
    </Trigger>
    <Trigger Property='IsPressed' Value='True'>
      <Setter TargetName='Edge' Property='Background' Value='#22FFFFFF'/>
    </Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>";

    private static ControlTemplate? _chip, _segment, _tick, _chipButton;
    private static ControlTemplate TickTemplate => _tick ??= (ControlTemplate)XamlReader.Parse(
        TickXaml.Replace("#D29A62", Hex(AccentColour)).Replace("#2A1A00", Hex(OnAccentColour)));
    private static ControlTemplate ChipButtonTemplate => _chipButton ??= (ControlTemplate)XamlReader.Parse(ChipButtonXaml);

    /// <summary>
    /// A tick box drawn as the rest of the window: a small rounded square, filled
    /// with the accent and ticked when on, its content beside it. The stock box
    /// was a white square from another program.
    /// </summary>
    public static T MakeTick<T>(T box) where T : CheckBox
    {
        box.Template = TickTemplate;
        box.Cursor = System.Windows.Input.Cursors.Hand;
        box.FocusVisualStyle = null;
        if (box.Content is string) box.Foreground = Ink;
        return box;
    }

    /// <summary>
    /// A small action in the chips' shape - "all pilots", "nobody", a group's
    /// name: a rounded outline that lights under the pointer. It does a thing
    /// once rather than staying on, so it has no tick.
    /// </summary>
    public static Button ChipButton(string text)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = text, FontSize = CaptionSize, Foreground = Sub },
            Template = ChipButtonTemplate,
            Padding = new Thickness(10, 3, 10, 3),
            Cursor = System.Windows.Input.Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, Gap1 + 2, Gap1 + 2),
            FocusVisualStyle = null,
        };
        System.Windows.Automation.AutomationProperties.SetName(button, text);
        return button;
    }
    private static ControlTemplate ChipTemplate => _chip ??= (ControlTemplate)XamlReader.Parse(ChipXaml);
    private static ControlTemplate SegmentTemplate => _segment ??= (ControlTemplate)XamlReader.Parse(SegmentXaml);

    private static Brush ChipLit = Frozen(Color.FromArgb(0x26, 210, 154, 98));   // the accent's, see UseAccent

    /// <summary>
    /// On or off, as a rounded chip with its words in it: lit in the accent with
    /// a tick while on, a faint outline while off. A row of these reads as "it
    /// shows here, here, not here" - the tick boxes it replaces read as a form.
    /// </summary>
    public static CheckBox Chip(string text, bool on) =>
        MakeChip(new CheckBox { Content = text, IsChecked = on, Margin = new Thickness(0, 0, Gap2, Gap2) });

    /// <summary>Gives a tick box - or one of a few, a radio button - the chip's face, keeping its content, state and handlers.</summary>
    public static T MakeChip<T>(T chip) where T : System.Windows.Controls.Primitives.ToggleButton
    {
        chip.Template = ChipTemplate;
        chip.Padding = new Thickness(10, 3, 10, 3);
        chip.FontSize = CaptionSize;
        chip.Cursor = System.Windows.Input.Cursors.Hand;
        chip.VerticalAlignment = VerticalAlignment.Center;
        chip.FocusVisualStyle = null;
        chip.HorizontalContentAlignment = HorizontalAlignment.Center;
        void Paint()
        {
            var lit = chip.IsChecked == true;
            chip.Background = lit ? ChipLit : Brushes.Transparent;
            chip.BorderBrush = lit ? Accent : chip.IsMouseOver ? Sub : FieldEdge;
            chip.Foreground = lit ? Ink : chip.IsMouseOver ? Ink : Sub;
        }
        chip.Checked += (_, _) => Paint();
        chip.Unchecked += (_, _) => Paint();
        chip.MouseEnter += (_, _) => Paint();
        chip.MouseLeave += (_, _) => Paint();
        Paint();
        return chip;
    }

    /// <summary>A row of chips: one line while they fit, an even grid when they do not. See <see cref="ChipRow"/>.</summary>
    public static Panel Chips(params CheckBox[] chips)
    {
        var row = new ChipRow { Margin = new Thickness(0, Gap2, 0, -Gap2) };
        foreach (var chip in chips) row.Children.Add(chip);
        return row;
    }

    /// <summary>
    /// One of a few, as segments on one plate - the picked one filled with the
    /// accent's tint inside the accent's outline, its words white; the others
    /// plain and grey. A thin line under a faint wash was all that told them
    /// apart, and it did not (owner, 28.12: "the switch reads badly"). Each
    /// segment is a RadioButton of <paramref name="group"/>, so a pick is still
    /// Checked on it.
    /// </summary>
    public static (Border Plate, List<RadioButton> Segments) Segments(string group, params (string Text, bool On)[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var all = new List<RadioButton>();
        foreach (var (text, on) in items)
        {
            var segment = new RadioButton
            {
                GroupName = group,
                Content = text,
                IsChecked = on,
                Template = SegmentTemplate,
                Padding = new Thickness(Gap3, 4, Gap3, 4),
                FontSize = CaptionSize,
                Cursor = System.Windows.Input.Cursors.Hand,
                FocusVisualStyle = null,
                Margin = new Thickness(1),
            };
            void Paint()
            {
                var lit = segment.IsChecked == true;
                segment.Background = lit ? AccentTint(0x40) : segment.IsMouseOver ? Frozen(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)) : Brushes.Transparent;
                segment.BorderBrush = lit ? Accent : Brushes.Transparent;
                segment.Foreground = lit ? Brushes.White : segment.IsMouseOver ? Ink : Sub;
            }
            segment.Checked += (_, _) => Paint();
            segment.Unchecked += (_, _) => Paint();
            segment.MouseEnter += (_, _) => Paint();
            segment.MouseLeave += (_, _) => Paint();
            Paint();
            all.Add(segment);
            row.Children.Add(segment);
        }

        var plate = new Border
        {
            Child = row,
            BorderBrush = FieldEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        return (plate, all);
    }
}
