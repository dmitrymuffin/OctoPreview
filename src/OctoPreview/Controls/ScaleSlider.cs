using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace OctoPreview.Controls;

/// <summary>
/// A 1-100 dial: slider plus a typed number that stay in agreement.
///
/// Both halves write to the same property, so each has to be able to update the
/// other without bouncing the change straight back - hence the re-entrancy guard.
/// The text box only commits on Enter or focus loss, so typing "100" does not
/// briefly apply "1" and then "10" on the way through.
/// </summary>
public sealed class ScaleSlider : Grid
{
    private readonly Slider _slider = new();
    private readonly TextBox _box = new();
    private bool _syncing;

    public event Action<int>? ValueChanged;

    public ScaleSlider(int minimum, int maximum)
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });

        // Never a stub: a row too narrow for the track puts its caption above it (Ui.LabelRow),
        // and the track keeps a width a thumb can travel.
        MinWidth = 150;

        _slider.Style = Chrome;
        _slider.Minimum = minimum;
        _slider.Maximum = maximum;
        _slider.IsSnapToTickEnabled = true;
        _slider.TickFrequency = 1;
        _slider.SmallChange = 1;
        _slider.LargeChange = 10;
        _slider.VerticalAlignment = VerticalAlignment.Center;
        _slider.Margin = new Thickness(0, 0, 8, 0);
        _slider.ValueChanged += (_, e) =>
        {
            if (_syncing) return;
            Commit((int)Math.Round(e.NewValue), fromSlider: true);
        };
        SetColumn(_slider, 0);
        Children.Add(_slider);

        _box.Background = Ui.FieldFill;
        _box.Foreground = Ui.FieldInk;
        _box.BorderBrush = Ui.FieldEdge;
        _box.BorderThickness = new Thickness(1);
        _box.TextAlignment = TextAlignment.Center;
        _box.VerticalContentAlignment = VerticalAlignment.Center;
        _box.KeyDown += (_, e) => { if (e.Key == Key.Enter) CommitFromText(); };
        _box.LostFocus += (_, _) => CommitFromText();
        SetColumn(_box, 1);
        Children.Add(_box);

        Value = minimum;
    }

    /// <summary>
    /// The look of every dial in the tool.
    ///
    /// The stock slider is drawn for a light theme: a white thumb on a pale groove,
    /// which on these panels was the brightest thing in the block and pulled the
    /// eye off the setting it belonged to. This is the same muted grey the disabled
    /// one happened to be - a thin groove, a filled part behind the thumb so the
    /// value reads without looking at the number, and a small square handle.
    ///
    /// Written as markup rather than built from FrameworkElementFactory: a Track
    /// takes its three pieces through properties, not a child collection, which in
    /// code turns into something nobody can read.
    /// </summary>
    private static readonly Style Chrome = (Style)XamlReader.Parse("""
        <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
               xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
               TargetType="Slider">
          <Setter Property="MinHeight" Value="18"/>
          <Setter Property="Focusable" Value="False"/>
          <Setter Property="Template">
            <Setter.Value>
              <ControlTemplate TargetType="Slider">
                <Grid Background="Transparent" VerticalAlignment="Center">
                  <Border Height="3" CornerRadius="2" Background="#3F454F" VerticalAlignment="Center"/>
                  <Track x:Name="PART_Track">
                    <Track.DecreaseRepeatButton>
                      <RepeatButton Command="Slider.DecreaseLarge" Focusable="False">
                        <RepeatButton.Template>
                          <ControlTemplate TargetType="RepeatButton">
                            <Border Height="3" CornerRadius="2" Background="#78808E"
                                    VerticalAlignment="Center"/>
                          </ControlTemplate>
                        </RepeatButton.Template>
                      </RepeatButton>
                    </Track.DecreaseRepeatButton>
                    <Track.IncreaseRepeatButton>
                      <RepeatButton Command="Slider.IncreaseLarge" Focusable="False">
                        <RepeatButton.Template>
                          <ControlTemplate TargetType="RepeatButton">
                            <Border Background="Transparent"/>
                          </ControlTemplate>
                        </RepeatButton.Template>
                      </RepeatButton>
                    </Track.IncreaseRepeatButton>
                    <Track.Thumb>
                      <Thumb Width="10" Height="15" Focusable="False">
                        <Thumb.Template>
                          <ControlTemplate TargetType="Thumb">
                            <Border Background="#BEC4CE" BorderBrush="#878F9C"
                                    BorderThickness="1" CornerRadius="2"/>
                          </ControlTemplate>
                        </Thumb.Template>
                      </Thumb>
                    </Track.Thumb>
                  </Track>
                </Grid>
              </ControlTemplate>
            </Setter.Value>
          </Setter>
        </Style>
        """);

    private int _value;

    public int Value
    {
        get => _value;
        set => Commit(value, fromSlider: false, raise: false);
    }

    /// <summary>Sets the value without firing <see cref="ValueChanged"/>.</summary>
    public void SetSilently(int value) => Commit(value, fromSlider: false, raise: false);

    private void CommitFromText()
    {
        if (int.TryParse(_box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var typed))
            Commit(typed, fromSlider: false);
        else
            Commit(_value, fromSlider: false, raise: false);   // reject junk, restore the last good value
    }

    private void Commit(int value, bool fromSlider, bool raise = true)
    {
        var clamped = (int)Math.Clamp(value, _slider.Minimum, _slider.Maximum);
        var changed = clamped != _value;
        _value = clamped;

        _syncing = true;
        try
        {
            if (!fromSlider) _slider.Value = clamped;
            _box.Text = clamped.ToString(CultureInfo.InvariantCulture);
        }
        finally { _syncing = false; }

        if (raise && changed) ValueChanged?.Invoke(clamped);
    }
}
