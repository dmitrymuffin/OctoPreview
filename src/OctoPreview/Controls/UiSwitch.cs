using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace OctoPreview.Controls;

/// <summary>
/// A switch: on or off, at a glance, at the end of a row. Green and to the
/// right is on. It is a CheckBox underneath, so the keyboard and screen readers
/// treat it as one.
/// </summary>
public static partial class Ui
{
    private const string SwitchXaml = """
        <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
               xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="CheckBox">
          <Setter Property="Cursor" Value="Hand"/>
          <Setter Property="Template">
            <Setter.Value>
              <ControlTemplate TargetType="CheckBox">
                <Grid Width="30" Height="17" Background="Transparent">
                  <Border x:Name="track" CornerRadius="8.5" Background="#3A3E47"/>
                  <Ellipse x:Name="knob" Width="13" Height="13" Fill="#9AA1AD" HorizontalAlignment="Left" Margin="2,0,0,0"/>
                </Grid>
                <ControlTemplate.Triggers>
                  <Trigger Property="IsChecked" Value="True">
                    <Setter TargetName="track" Property="Background" Value="#2F6F3E"/>
                    <Setter TargetName="knob" Property="Fill" Value="#5FBF70"/>
                    <Setter TargetName="knob" Property="HorizontalAlignment" Value="Right"/>
                    <Setter TargetName="knob" Property="Margin" Value="0,0,2,0"/>
                  </Trigger>
                  <Trigger Property="IsMouseOver" Value="True">
                    <Setter TargetName="track" Property="Opacity" Value="0.85"/>
                  </Trigger>
                  <Trigger Property="IsEnabled" Value="False">
                    <Setter Property="Opacity" Value="0.5"/>
                  </Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate>
            </Setter.Value>
          </Setter>
        </Style>
        """;

    private static Style? _switch;

    /// <summary>
    /// The same switch with its caption after it, for a setting on a line of
    /// its own. The rule, Fluent's: a switch for what takes effect the moment
    /// it is flipped; a tick for picking items inside a form or a list, where
    /// something else - a button, a report - acts on the choice.
    /// </summary>
    private const string ToggleXaml = """
        <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
               xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="CheckBox">
          <Setter Property="Cursor" Value="Hand"/>
          <Setter Property="Template">
            <Setter.Value>
              <ControlTemplate TargetType="CheckBox">
                <StackPanel Orientation="Horizontal" Background="Transparent">
                  <Grid Width="30" Height="17" VerticalAlignment="Center">
                    <Border x:Name="track" CornerRadius="8.5" Background="#3A3E47"/>
                    <Ellipse x:Name="knob" Width="13" Height="13" Fill="#9AA1AD" HorizontalAlignment="Left" Margin="2,0,0,0"/>
                  </Grid>
                  <ContentPresenter Margin="10,0,0,0" VerticalAlignment="Center" RecognizesAccessKey="False"/>
                </StackPanel>
                <ControlTemplate.Triggers>
                  <Trigger Property="IsChecked" Value="True">
                    <Setter TargetName="track" Property="Background" Value="#2F6F3E"/>
                    <Setter TargetName="knob" Property="Fill" Value="#5FBF70"/>
                    <Setter TargetName="knob" Property="HorizontalAlignment" Value="Right"/>
                    <Setter TargetName="knob" Property="Margin" Value="0,0,2,0"/>
                  </Trigger>
                  <Trigger Property="IsMouseOver" Value="True">
                    <Setter TargetName="track" Property="Opacity" Value="0.85"/>
                  </Trigger>
                  <Trigger Property="IsEnabled" Value="False">
                    <Setter Property="Opacity" Value="0.5"/>
                  </Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate>
            </Setter.Value>
          </Setter>
        </Style>
        """;

    private static Style? _toggle;

    /// <summary>A setting on a line of its own, as a switch with its caption: the same CheckBox and events as <see cref="Check"/>.</summary>
    public static CheckBox Toggle(string text, bool isChecked) => MakeToggle(Check(text, isChecked));

    /// <summary>Gives a tick box made elsewhere the look of a switch with its caption.</summary>
    public static CheckBox MakeToggle(CheckBox box)
    {
        _toggle ??= (Style)XamlReader.Parse(ToggleXaml);
        box.Style = _toggle;
        return box;
    }

    /// <summary>The bare switch's look, for a box that sits beside a caption of its own.</summary>
    public static CheckBox MakeSwitch(CheckBox box)
    {
        _switch ??= (Style)XamlReader.Parse(SwitchXaml);
        box.Style = _switch;
        return box;
    }

    /// <summary>A switch that calls <paramref name="flipped"/> when the player flips it - not when the code sets it.</summary>
    public static CheckBox Switch(bool on, Action<bool> flipped)
    {
        _switch ??= (Style)XamlReader.Parse(SwitchXaml);
        var box = new CheckBox { Style = _switch, IsChecked = on, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        box.Click += (_, _) => flipped(box.IsChecked == true);
        return box;
    }
}
