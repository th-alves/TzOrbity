using System.Windows.Markup;

namespace TzOrbity;

/// <summary>Dicas, menus e barras de rolagem com a cara da ilha. Sem isto vinham brancos e quadrados, do tema claro do Windows.</summary>
static class PopupStyle
{
    internal static void Apply(Application app)
    {
        if (app.Resources.Contains(typeof(ToolTip))) return;
        var styles = (ResourceDictionary)XamlReader.Parse("""
            <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <Style TargetType="ToolTip">
                <Setter Property="Foreground" Value="#F2F2F5"/><Setter Property="FontSize" Value="12"/>
                <Setter Property="HasDropShadow" Value="False"/><Setter Property="MaxWidth" Value="360"/>
                <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ToolTip">
                  <Border Background="#FF1E1F23" BorderBrush="#2EFFFFFF" BorderThickness="1" CornerRadius="9" Padding="10,6" SnapsToDevicePixels="True">
                    <ContentPresenter><ContentPresenter.Resources><Style TargetType="TextBlock"><Setter Property="TextWrapping" Value="Wrap"/></Style></ContentPresenter.Resources></ContentPresenter>
                  </Border>
                </ControlTemplate></Setter.Value></Setter>
              </Style>
              <Style TargetType="ContextMenu">
                <Setter Property="Foreground" Value="#F2F2F5"/><Setter Property="FontSize" Value="13"/><Setter Property="HasDropShadow" Value="False"/>
                <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ContextMenu">
                  <Border Background="#FF17181B" BorderBrush="#2EFFFFFF" BorderThickness="1" CornerRadius="14" Padding="5" SnapsToDevicePixels="True">
                    <ScrollViewer VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled" CanContentScroll="False">
                      <ItemsPresenter KeyboardNavigation.DirectionalNavigation="Cycle"/>
                    </ScrollViewer>
                  </Border>
                </ControlTemplate></Setter.Value></Setter>
              </Style>
              <Style TargetType="MenuItem">
                <Setter Property="Foreground" Value="#F2F2F5"/><Setter Property="FocusVisualStyle" Value="{x:Null}"/>
                <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="MenuItem">
                  <Border x:Name="B" Background="Transparent" CornerRadius="9" Padding="10,7,14,7" MinWidth="170">
                    <Grid>
                      <Grid.ColumnDefinitions><ColumnDefinition Width="22"/><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                      <ContentPresenter ContentSource="Icon" VerticalAlignment="Center" HorizontalAlignment="Left"/>
                      <Path x:Name="C" Data="M1,5 L4.5,8.5 L11,1.5" Stroke="{DynamicResource TzAccent}" StrokeThickness="1.8" StrokeStartLineCap="Round" StrokeEndLineCap="Round" StrokeLineJoin="Round" VerticalAlignment="Center" HorizontalAlignment="Left" Visibility="Collapsed"/>
                      <ContentPresenter Grid.Column="1" ContentSource="Header" RecognizesAccessKey="True" VerticalAlignment="Center"/>
                      <TextBlock Grid.Column="2" Text="{TemplateBinding InputGestureText}" Foreground="#8E8E96" Margin="18,0,0,0" VerticalAlignment="Center"/>
                    </Grid>
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="B" Property="Background" Value="#1FFFFFFF"/></Trigger>
                    <Trigger Property="IsChecked" Value="True"><Setter TargetName="C" Property="Visibility" Value="Visible"/></Trigger>
                    <Trigger Property="IsEnabled" Value="False"><Setter Property="Foreground" Value="#6B6B73"/></Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate></Setter.Value></Setter>
              </Style>
              <Style x:Key="{x:Static MenuItem.SeparatorStyleKey}" TargetType="Separator">
                <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Separator"><Border Height="1" Margin="10,5" Background="#1FFFFFFF"/></ControlTemplate></Setter.Value></Setter>
              </Style>
              <Style TargetType="ScrollBar">
                <Setter Property="Background" Value="Transparent"/>
                <Style.Triggers>
                  <Trigger Property="Orientation" Value="Vertical"><Setter Property="Width" Value="10"/><Setter Property="MinWidth" Value="10"/><Setter Property="Template"><Setter.Value>
                    <ControlTemplate TargetType="ScrollBar">
                      <Border Background="Transparent"><Track x:Name="PART_Track" IsDirectionReversed="True">
                        <Track.DecreaseRepeatButton><RepeatButton Command="ScrollBar.PageUpCommand" Focusable="False" Opacity="0"><RepeatButton.Template><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>
                        <Track.IncreaseRepeatButton><RepeatButton Command="ScrollBar.PageDownCommand" Focusable="False" Opacity="0"><RepeatButton.Template><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.IncreaseRepeatButton>
                        <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType="Thumb"><Border Background="Transparent"><Border x:Name="T" Width="6" Margin="2,3" CornerRadius="3" Background="#4DFFFFFF"/></Border>
                          <ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="T" Property="Background" Value="#80FFFFFF"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
                      </Track></Border>
                    </ControlTemplate>
                  </Setter.Value></Setter></Trigger>
                  <Trigger Property="Orientation" Value="Horizontal"><Setter Property="Height" Value="10"/><Setter Property="MinHeight" Value="10"/><Setter Property="Template"><Setter.Value>
                    <ControlTemplate TargetType="ScrollBar">
                      <Border Background="Transparent"><Track x:Name="PART_Track" >
                        <Track.DecreaseRepeatButton><RepeatButton Command="ScrollBar.PageLeftCommand" Focusable="False" Opacity="0"><RepeatButton.Template><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>
                        <Track.IncreaseRepeatButton><RepeatButton Command="ScrollBar.PageRightCommand" Focusable="False" Opacity="0"><RepeatButton.Template><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.IncreaseRepeatButton>
                        <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType="Thumb"><Border Background="Transparent"><Border x:Name="T" Height="6" Margin="3,2" CornerRadius="3" Background="#4DFFFFFF"/></Border>
                          <ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="T" Property="Background" Value="#80FFFFFF"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
                      </Track></Border>
                    </ControlTemplate>
                  </Setter.Value></Setter></Trigger>
                </Style.Triggers>
              </Style>
            </ResourceDictionary>
            """);
        foreach (var key in styles.Keys.Cast<object>().ToArray())
        {
            var style = (Style)styles[key];
            if (style.TargetType == typeof(ToolTip) || style.TargetType == typeof(ContextMenu)) style.Setters.Add(new Setter(Control.FontFamilyProperty, K.Font));
            app.Resources[key] = style;
        }
    }
}
