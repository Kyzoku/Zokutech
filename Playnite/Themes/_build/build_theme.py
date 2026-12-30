# Builds "Helium Tweaked.pthm" and "Helium Tweaked (Pastel).pthm" (each with its own theme Id, separate from Helium)
# from the merged base theme. Usage:  python build_theme.py   (needs Python 3; no extra packages)
# Bump the version string in `variants` each time so the packages install over the previous build.
import zipfile, re, subprocess, xml.etree.ElementTree as ET
import os
# Run from Themes\_build. Reads the merged base theme from the Themes folder and writes the finished .pthm files there.
HERE = os.path.dirname(os.path.abspath(__file__))
OUTDIR = os.path.dirname(HERE) + os.sep
BASE = OUTDIR + 'Helium Tweaked - Base.pthm'   # clean Helium 1.71.5 + my original tweaks (input only, don't install)

def nomirror(t, band=False):
    t = t.replace('<Border Name="FastBlurGrid" Opacity="0.25" VerticalAlignment="Top">',
                  '<Border Name="FastBlurGrid" Opacity="0.25" VerticalAlignment="Top" Visibility="Collapsed"><!-- CUSTOM: mirrored blur below header disabled -->', 1)
    # Play bar: solid backing so the header image doesn't show through, and no blurred image copy
    old = '<Grid Name="DetailsHeader">'
    assert t.count(old) == 1
    t = t.replace(old, old + '\r\n                                        <!-- CUSTOM: solid backing behind Play bar (raised look) -->\r\n                                        <Border>\r\n                                            <Border.Background>\r\n                                                <LinearGradientBrush StartPoint="0.5,0" EndPoint="0.5,1">\r\n                                                    <GradientStop Color="#454C59" Offset="0"/>\r\n                                                    <GradientStop Color="#30353E" Offset="0.40"/>\r\n                                                    <GradientStop Color="#22262C" Offset="1"/>\r\n                                                </LinearGradientBrush>\r\n                                            </Border.Background>\r\n                                            <Border.Effect>\r\n                                                <DropShadowEffect Color="Black" Direction="270" ShadowDepth="6" BlurRadius="22" Opacity="0.85" RenderingBias="Performance"/>\r\n                                            </Border.Effect>\r\n                                        </Border>\r\n                                        <Border Height="1" VerticalAlignment="Top" Background="#6A7382"/>', 1)
    old = '<Border Height="{Binding ElementName=DetailsHeader, Path=Height}" ClipToBounds="True">'
    assert t.count(old) == 1
    t = t.replace(old, '<Border Height="{Binding ElementName=DetailsHeader, Path=Height}" ClipToBounds="True" Visibility="Collapsed"><!-- CUSTOM: image blur behind Play bar disabled -->', 1)
    old = '<StackPanel Grid.Row="0" Name="DetailsTop" VerticalAlignment="Top">'
    assert t.count(old) == 1
    t = t.replace(old, '<StackPanel Grid.Row="0" Name="DetailsTop" VerticalAlignment="Top" Panel.ZIndex="1"><!-- CUSTOM: so the Play bar shadow draws over the details below -->', 1)
    # description box: a little more room at the top so the cover clears the Play bar shadow
    old = 'Margin="20,0,30,0" Padding="15,10,15,10">'
    assert t.count(old) == 1
    t = t.replace(old, 'Margin="20,0,30,0" Padding="15,18,15,10"><!-- CUSTOM: top padding was 10 -->', 1)
    # header: height follows a 1920x620 (Steam hero) shape, image fills only the header, not behind the Play bar
    old = '<Grid Name="HeaderImagesGrid" Height="{Settings CalculatedGameDetailsIndentation}" MinHeight="310">'
    assert t.count(old) == 1
    t = t.replace(old, '<Grid Name="HeaderImagesGrid" MinHeight="310" MaxHeight="620">\r\n'
        '                                        <!-- CUSTOM: invisible sizer - header height = width x 620/1920 (was Settings CalculatedGameDetailsIndentation) -->\r\n'
        '                                        <Viewbox Stretch="Uniform" VerticalAlignment="Top" IsHitTestVisible="False" Opacity="0"><Border Width="1920" Height="620"/></Viewbox>', 1)
    for old, new in [
        ('<Grid Grid.Row="0" Height="{Binding ElementName=DetailsTop, Path=ActualHeight}"\r\n                                      Name="BorderImageBackground">',
         '<Grid Grid.Row="0" Height="{Binding ElementName=HeaderImagesGrid, Path=ActualHeight}" VerticalAlignment="Top"\r\n                                      Name="BorderImageBackground"><!-- CUSTOM: was DetailsTop height -->'),
        ('<Grid Background="#141414" Height="{Binding ElementName=DetailsTop, Path=ActualHeight}">',
         '<Grid Background="#141414" Height="{Binding ElementName=HeaderImagesGrid, Path=ActualHeight}">')]:
        assert t.count(old) == 1, old[:60]
        t = t.replace(old, new, 1)
    i = t.index('<FadeImage x:Name="PART_ImageBackground"')
    j = t.index('>', i)
    tag = t[i:j]
    nt = tag.replace('HorizontalAlignment="{DynamicResource DetailsViewBackgroundHorizontalAlignment}"', 'HorizontalAlignment="Stretch"').replace('VerticalAlignment="{DynamicResource DetailsViewBackgroundVerticalAlignment}"', 'VerticalAlignment="Stretch"')
    assert 'HorizontalAlignment="Stretch"' in nt and 'VerticalAlignment="Stretch"' in nt, nt
    t = t[:i] + nt + t[j:]
    # image no longer fades out at the bottom (the fade let the window colour show through as a haze)
    hi = t.index('Name="HeaderImagesGrid"')
    for old in ['<GradientStop Color="Black" Offset="0.90"/>', '<GradientStop Color="Black" Offset="0.75"/>']:
        k = t.index(old)
        assert k < hi, old
        t = t[:k] + '<GradientStop Color="Black" Offset="1"/>' + t[k+len(old):]
    if band:
        return title_band(t)
    # game title: Bahnschrift, tight outline-style shadow + soft drop shadow
    i = t.index('Name="PART_TextDisplayName"')
    ts = t.rindex('<TextBlock', 0, i)
    te = t.index('</TextBlock>', i)
    block = t[ts:te]
    nb = block.replace('FontFamily="{DynamicResource FontFamily}"', 'FontFamily="Bahnschrift SemiBold, Bahnschrift, Segoe UI"', 1)
    nb = nb.replace('FontWeight="Medium"', 'FontWeight="Normal"', 1)
    nb = nb.replace('BlurRadius="10"', 'BlurRadius="4"', 1)
    assert nb.count('Bahnschrift') == 2 and 'BlurRadius="4"' in nb
    t = t[:ts] + nb + t[te:]
    bs = t.rindex('</Border.Style>', 0, ts)
    ins = '</Border.Style>\r\n                                                <!-- CUSTOM: soft drop shadow behind the game title -->\r\n                                                <Border.Effect>\r\n                                                    <DropShadowEffect Color="Black" Direction="270" ShadowDepth="2" BlurRadius="16" Opacity="0.85" RenderingBias="Performance"/>\r\n                                                </Border.Effect>'
    t = t[:bs] + ins + t[bs+len('</Border.Style>'):]
    return t

def title_band(t):
    i = t.index('Name="PART_TextDisplayName"')
    ts = t.rindex('<TextBlock', 0, i)
    bstart = t.rindex('<Border DockPanel.Dock="Left" Margin="0,10,0,0"', 0, ts)
    te = t.index('</TextBlock>', i) + len('</TextBlock>')
    bend = t.index('</Border>', te) + len('</Border>')
    old_border = t[bstart:bend]
    st = old_border[old_border.index('<Border.Style>'):old_border.index('</Border.Style>') + len('</Border.Style>')]
    # remove the title from over the image
    line_start = t.rindex('\n', 0, bstart) + 1
    t = t[:line_start] + t[bend:].lstrip(' ') if t[line_start:bstart].strip() == '' else t[:bstart] + t[bend:]
    offs = [(-1.5,-1.5),(0,-1.5),(1.5,-1.5),(-1.5,0),(1.5,0),(-1.5,1.5),(0,1.5),(1.5,1.5)]
    outline = '\n'.join(
        f'            <TextBlock Text="{{Binding Text, ElementName=PART_TextDisplayName}}" Foreground="Black"><TextBlock.RenderTransform><TranslateTransform X="{x}" Y="{y}"/></TextBlock.RenderTransform></TextBlock>'
        for x, y in offs)
    band = f"""<!-- CUSTOM: game name as the top row of the Play bar -->
<Border DockPanel.Dock="Top" Margin="0,-1.5,0,4.5" Tag="{{DynamicResource DetailsViewDisplayGameNameIfLogoVisible}}">
    {st}
    <Grid>
        <Grid.Resources>
            <Style TargetType="TextBlock">
                <Setter Property="FontFamily" Value="Nunito Black, Segoe UI"/>
                <Setter Property="FontWeight" Value="Black"/>
                <Setter Property="FontSize" Value="{{DynamicResource FontSizeLargest}}"/>
                <Setter Property="TextWrapping" Value="Wrap"/>
                <Setter Property="VerticalAlignment" Value="Center"/>
            </Style>
        </Grid.Resources>
        <!-- 1.5px black outline: eight offset copies behind the white text -->
{outline}
        <TextBlock Name="PART_TextDisplayName" Foreground="White"/>
    </Grid>
</Border>
"""
    ind = ' ' * 48
    band = '\r\n'.join((ind + l) if l.strip() else l for l in band.replace('\r\n', '\n').split('\n'))
    hr = t.index('x:Name="HeaderRow"')
    anchor = t.index('</DockPanel.Resources>', hr) + len('</DockPanel.Resources>')
    a_line = t.index('\n', anchor) + 1
    t = t[:a_line] + band + t[a_line:]
    return t


SCROLL = '''﻿<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">

    <!-- CUSTOM: scrollbar sits in its own column with a separator on its left, instead of overlapping the content.
         Delete this file to go back to the stock behaviour. -->
    <Style x:Key="DetailsScrollViewer" TargetType="{x:Type ScrollViewer}" BasedOn="{StaticResource BaseStyle}">
        <Setter Property="Template">
            <Setter.Value>
                <ControlTemplate TargetType="{x:Type ScrollViewer}">
                    <Grid UseLayoutRounding="True" SnapsToDevicePixels="True">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="*" />
                            <ColumnDefinition Width="Auto" />
                        </Grid.ColumnDefinitions>
                        <ScrollContentPresenter Grid.Column="0" Grid.Row="0"
                                                Margin="{TemplateBinding Padding}" Content="{TemplateBinding Content}"
                                                ContentTemplate="{TemplateBinding ContentTemplate}"
                                                CanContentScroll="{TemplateBinding CanContentScroll}" />

                        <Border Grid.Column="1" Grid.Row="0"
                                BorderBrush="#08090B"
                                BorderThickness="3,0,0,0" UseLayoutRounding="True" SnapsToDevicePixels="True"
                                Visibility="{TemplateBinding ComputedVerticalScrollBarVisibility}">
                            <Border.Background>
                                <!-- trench: dark walls, slightly lighter floor -->
                                <LinearGradientBrush StartPoint="0,0.5" EndPoint="1,0.5">
                                    <GradientStop Color="#0A0B0D" Offset="0"/>
                                    <GradientStop Color="#1C1F24" Offset="0.5"/>
                                    <GradientStop Color="#0A0B0D" Offset="1"/>
                                </LinearGradientBrush>
                            </Border.Background>
                            <ScrollBar x:Name="PART_VerticalScrollBar"
                                       Value="{Binding Path=VerticalOffset, Mode=OneWay, RelativeSource={RelativeSource TemplatedParent}}"
                                       ViewportSize="{TemplateBinding ViewportHeight}"
                                       Minimum="0" Maximum="{TemplateBinding ScrollableHeight}" Orientation="Vertical"
                                       AutomationProperties.AutomationId="VerticalScrollBar" />
                        </Border>
                    </Grid>
                    <ControlTemplate.Triggers>
                        <Trigger SourceName="PART_VerticalScrollBar" Property="IsVisible" Value="True">
                            <Setter Property="IsTabStop" Value="True"/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
        <Style.Triggers>
            <Trigger Property="DataContext" Value="{x:Null}">
                <Setter Property="Visibility" Value="Collapsed" />
            </Trigger>
        </Style.Triggers>
    </Style>
</ResourceDictionary>
'''.replace('\n', '\r\n')

def gallery(t):
    """Swap the Screenshot Utilities panel for the Screenshot Gallery add-on's viewer (same panel look)."""
    start_tag = '<StackPanel Name="ScreenshotUtilities"'
    assert t.count(start_tag) == 1, 'Screenshot Utilities panel not found'
    i = t.index(start_tag)
    depth, end = 0, None
    for m in re.finditer(r'<StackPanel\b[^>]*?(/?)>|</StackPanel>', t[i:]):
        if m.group(0).startswith('</'):
            depth -= 1
        elif m.group(1) != '/':
            depth += 1
        if depth == 0:
            end = i + m.end()
            break
    assert end
    open_tag = t[i:t.index('>', i) + 1]
    new_open = open_tag.replace('Name="ScreenshotUtilities"', 'Name="ScreenshotGallery"').replace(
        'Plugin=ScreenshotUtilities, Path=IsViewerControlVisible', 'Plugin=ScreenshotGallery, Path=HasScreenshots')
    assert 'ScreenshotGallery, Path=HasScreenshots' in new_open, new_open
    ind = t[t.rindex('\n', 0, i) + 1:i]
    lines = [
        new_open.replace('\r\n', '\n').replace('\n', '\r\n'),
        '    <!-- CUSTOM: Screenshot Gallery add-on (replaces Screenshot Utilities; never steals focus or scrolls the page) -->',
        '    <Label Content="Screenshots" Style="{DynamicResource FeedSectionLabel}"/>',
        '    <Grid>',
        '        <Border Style="{DynamicResource OutlineBorderSidePanelsBorder}" />',
        '        <!-- CUSTOM: flat fill = outer colour of the panel gradient (what the other panels mostly show), not the radial glow -->',
        '        <Border Style="{DynamicResource OutlineBorderSidePanels}" Background="#1A536868" />',
        '        <Border Padding="10,10,10,8">',
        '            <ContentControl x:Name="ScreenshotGallery_Viewer" />',
        '        </Border>',
        '    </Grid>',
        '</StackPanel>']
    block = lines[0] + '\r\n' + '\r\n'.join(ind + l for l in lines[1:])
    return t[:i] + block + t[end:]

def files_by_address(t):
    """Any link pointing to a local file/folder goes to the File Links row, whatever its name (needs Playnite Toolkit;
    without it the name list still applies). Added after the name-based rows so it wins over them (but before the blank-name Hidden rule)."""
    # File Links is decided by address only: drop the old name rules (Directory / Map / Walkthrough), so a website
    # link with one of those names goes to Info like other web links.
    t, n = re.subn(r'[ \t]*<DataTrigger Binding="\{Binding Name\}" Value="(Directory|Map|Walkthrough)">'
                   r'<Setter Property="Tag" Value="Files" /></DataTrigger>\r?\n', '', t)
    assert n == 3, 'File Links name rules not found (%d)' % n
    t = t.replace('<!-- File Links (local files) -->',
                  '<!-- File Links: local files/folders only, decided by address (Playnite Toolkit rule further down) -->', 1)
    k = t.index('<Style x:Key="LinkClassifier" TargetType="ContentPresenter">')
    end = t.index('</Style.Triggers>', k)
    hidden = t.find('<!-- Hidden:', k, end)   # keep blank-name links hidden: insert before that block
    e = hidden if hidden >= 0 else end
    ind = t[t.rindex('\n', 0, end) + 1:end]
    ind = t[t.rindex('\n', 0, e) + 1:e] if hidden >= 0 else ind + '    '
    trig = ('<!-- CUSTOM: local files/folders ({InstallDir}\\..., D:\\..., \\\\server\\...) always go to File Links (Playnite Toolkit) -->\r\n'
            + ind + '<DataTrigger Binding="{Binding Url, Converter={PluginConverter Plugin=PlayniteToolkit, Converter=LinkRowConverter}}" Value="Files">'
            '<Setter Property="Tag" Value="Files" /></DataTrigger>\r\n\r\n' + ind)
    return t[:e] + trig + t[e:]

def file_link_icons(t):
    """Links in the File Links row get a fixed icon instead of ThemeExtras' URL lookup, which can't read local
    paths like {InstallDir}\\Walkthrough #1.pdf (the '#' and the {variable} confuse it)."""
    k = t.index('x:Key="PropertyItemLinksPanelButton"')
    i = t.index('<Viewbox DockPanel.Dock="Left" Margin="0,0,5,0" Width="18" Height="18"', k)
    j = t.index('</Viewbox>', i) + len('</Viewbox>')
    old = t[i:j]
    assert 'UrlToAsyncIconConverter' in old
    ind = t[t.rindex('\n', 0, i) + 1:i]
    themeextras = old.replace('<Viewbox DockPanel.Dock="Left" Margin="0,0,5,0" Width="18" Height="18"',
                              '<Viewbox Margin="0,0,5,0" Width="18" Height="18"', 1)
    files_trigger = '<DataTrigger Binding="{Binding Tag, RelativeSource={RelativeSource AncestorType=ContentPresenter}}" Value="Files">'
    new = (
        '<!-- CUSTOM: File Links row shows an icon by file type (Playnite Toolkit); other rows use ThemeExtras -->\r\n'
        + ind + '<Grid DockPanel.Dock="Left" VerticalAlignment="Center">\r\n'
        + ind + '    <Grid>\r\n'
        + ind + '        <Grid.Style><Style TargetType="Grid"><Style.Triggers>' + files_trigger
        + '<Setter Property="Visibility" Value="Collapsed"/></DataTrigger></Style.Triggers></Style></Grid.Style>\r\n'
        + ind + '        ' + themeextras.replace('\n', '\n        ') + '\r\n'
        + ind + '    </Grid>\r\n'
        + ind + '    <Viewbox Margin="0,0,5,0" Width="18" Height="18" RenderOptions.ClearTypeHint="Enabled">\r\n'
        + ind + '        <Viewbox.Style><Style TargetType="Viewbox"><Setter Property="Visibility" Value="Collapsed"/><Style.Triggers>'
        + files_trigger + '<Setter Property="Visibility" Value="Visible"/></DataTrigger></Style.Triggers></Style></Viewbox.Style>\r\n'
        + ind + '        <!-- icon by file type from the Playnite Toolkit add-on; a book icon if it isn\'t installed -->\r\n'
        + ind + '        <TextBlock FontFamily="{DynamicResource FontIcoFont}" FontWeight="Light" Foreground="{TemplateBinding Foreground}"\r\n'
        + ind + '                   Text="{Binding Url, Converter={PluginConverter Plugin=PlayniteToolkit, Converter=LinkGlyphConverter}, FallbackValue=&#xead1;}"/>\r\n'
        + ind + '    </Viewbox>\r\n'
        + ind + '</Grid>')
    return t[:i] + new + t[j:]

def no_hover_bounce(t):
    """The DuplicateHider source-selector slot next to the game name switches from Collapsed to Visible on hover.
    It's 25 px tall, so with the header-image layout the name row grew a few pixels and the centred name shifted:
    a 'bounce'. Put it in a zero-size Canvas so showing it never changes the row's size."""
    i = t.index('<ContentControl x:Name="DuplicateHider_SourceSelector"')
    j = t.index('/>', i) + 2
    old = t[i:j]
    ind = t[t.rindex('\n', 0, i) + 1:i]
    inner = old
    inner = re.sub(r'\s+HorizontalAlignment="Right"', '', inner)
    inner = re.sub(r'\s+DockPanel\.Dock="Right"', '', inner)
    inner = re.sub(r'\s+Margin="0,0,0,0"', '', inner)
    inner = inner.replace('<ContentControl x:Name="DuplicateHider_SourceSelector"',
                          '<ContentControl x:Name="DuplicateHider_SourceSelector" Canvas.Right="0" Canvas.Top="-12.5"', 1)
    assert 'DockPanel.Dock' not in inner, inner
    new = ('<!-- CUSTOM: zero-size holder, so the selector appearing on hover can\'t resize the row (the name used to "bounce") -->\r\n'
           + ind + '<Canvas DockPanel.Dock="Right" Width="0" Height="0" VerticalAlignment="Center" ClipToBounds="False">\r\n'
           + ind + '    ' + inner.replace('\n', '\n    ') + '\r\n'
           + ind + '</Canvas>')
    return t[:i] + new + t[j:]

def capped_fields_left(t):
    """Developer, Publisher and Series have a MaxWidth. When a longer value elsewhere (e.g. a long platform name) widens
    the value column, WPF centres a width-capped control in the extra space, so pin these to the left."""
    for name in ('Developers', 'Publishers', 'Series'):
        old = '<ItemsControl Name="PART_Items%s" MaxWidth=' % name
        assert t.count(old) == 1, name
        t = t.replace(old, '<ItemsControl Name="PART_Items%s" HorizontalAlignment="Left" MaxWidth=' % name, 1)
    return t

def bold_list_names(t):
    """Game names under the header images in the Details list: Nunito Black (same as the big title), a bit larger."""
    old = '<TextBlock Text="{Binding DisplayName}" TextTrimming="CharacterEllipsis" x:Name="DisplayName"'
    assert t.count(old) == 1
    return t.replace(old, old + ' FontFamily="Nunito Black, Segoe UI" FontWeight="Black" FontSize="17"', 1)

def list_scroll_trench(t):
    '''Game list (Details view): same recessed |o| scrollbar column as the details pane. The style is defined on the
    list itself so it applies to that list's ScrollViewer only.'''
    style = SCROLL[SCROLL.index('<Style x:Key="DetailsScrollViewer"'):SCROLL.index('<Style.Triggers>')] + '</Style>'
    head = style[:style.index('>') + 1]
    style = style.replace(head, '<Style TargetType="{x:Type ScrollViewer}">', 1)
    style = style.replace('<ScrollContentPresenter ', '<ScrollContentPresenter x:Name="PART_ScrollContentPresenter" ', 1)
    old = '<Border Grid.Column="1" Grid.Row="0"'
    assert style.count(old) == 1
    style = style.replace(old, '<Border x:Name="ListTrench" Grid.Column="1" Grid.Row="0"', 1)
    # mirrored strip down the left edge (no scrollbar in it), so the list is framed on both sides
    a, b = style.index('<Border x:Name="ListTrench"'), style.index('</Border.Background>')
    left = style[a:b].replace('x:Name="ListTrench"', 'x:Name="ListTrenchLeft"').replace('Grid.Column="1"', 'Grid.Column="0"').replace(
        'BorderThickness="3,0,0,0"', 'Width="20" BorderThickness="0,0,3,0"') + '</Border.Background>\r\n                        </Border>\r\n                        '
    style = style.replace('<ColumnDefinition Width="*" />', '<ColumnDefinition Width="Auto" />\r\n                            <ColumnDefinition Width="*" />', 1)
    style = style.replace('Grid.Column="1" Grid.Row="0"', 'Grid.Column="2" Grid.Row="0"', 1)
    style = style.replace('x:Name="PART_ScrollContentPresenter" Grid.Column="0"', 'x:Name="PART_ScrollContentPresenter" Grid.Column="1"', 1)
    a = style.index('<ScrollContentPresenter ')
    style = style[:a] + left + style[a:]
    anchor = '<ExtendedListBox.GroupStyle>'
    assert t.count(anchor) == 1
    ind = t[t.rindex('\n', 0, t.index(anchor)) + 1:t.index(anchor)]
    # Set directly on the list's own ScrollViewer (via a copy of the ListBox template). A style in the list's
    # Resources would also be picked up by the right-click menus of the games.
    lines = ['<!-- CUSTOM: recessed scrollbar columns beside the game list -->',
             '<ExtendedListBox.Template>',
             '    <ControlTemplate TargetType="{x:Type ListBox}">',
             '        <Border BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}"',
             '                Background="{TemplateBinding Background}" CornerRadius="{DynamicResource ControlCornerRadius}">',
             '            <ScrollViewer Focusable="False"',
             '                          HorizontalScrollBarVisibility="{TemplateBinding ScrollViewer.HorizontalScrollBarVisibility}"',
             '                          VerticalScrollBarVisibility="{TemplateBinding ScrollViewer.VerticalScrollBarVisibility}"',
             '                          CanContentScroll="{TemplateBinding ScrollViewer.CanContentScroll}">',
             '                <ScrollViewer.Style>',
             '                    ' + style,
             '                </ScrollViewer.Style>',
             '                <ItemsPresenter SnapsToDevicePixels="{TemplateBinding SnapsToDevicePixels}" Margin="{TemplateBinding Padding}"/>',
             '            </ScrollViewer>',
             '        </Border>',
             '    </ControlTemplate>',
             '</ExtendedListBox.Template>']
    block = ('\r\n' + ind).join(lines) + '\r\n' + ind
    return t.replace(anchor, block + anchor, 1)

def row_top_space(t):
    """2 px more above the header, so the space above it matches the space below the name."""
    old = '<Border Name="PART_PanelHost" Padding="15,6,15,6"'
    assert t.count(old) == 1
    return t.replace(old, '<Border Name="PART_PanelHost" Padding="15,8,15,6"', 1)

def row_hover_lines(t):
    """Lines along the top and bottom of the hovered game. Drawn over the row, so nothing moves."""
    # the lines go beside the "Border" element in the Grid: a Border can only hold one child
    m = re.search(r'<Border x:Name="Border"[^>]*>\s*<ContentPresenter />\s*</Border>', t)
    assert m
    old = m.group(0)
    t = t.replace(old, old + '\r\n                        <!-- CUSTOM: top and bottom lines on hover -->'
                  '\r\n                        <Border x:Name="HoverLines" BorderBrush="#000000" BorderThickness="0,2,0,2" Visibility="Hidden" IsHitTestVisible="False" SnapsToDevicePixels="True" />', 1)
    # selected game: the same lines in light blue, listed after the black hover lines so they stay under the mouse
    old = '<Border x:Name="HoverLines"'
    k = t.index('/>', t.index(old)) + 2
    t = t[:k] + '\r\n                        <Border x:Name="SelectedLines" BorderBrush="#A9C7EE" BorderThickness="0,2,0,2" Visibility="Hidden" IsHitTestVisible="False" SnapsToDevicePixels="True" />' + t[k:]
    old = '<Setter Property="Background" Value="{DynamicResource DetailsViewItemIsSelectedBackgroundBrush}" TargetName="Border"/>'
    assert t.count(old) == 1
    t = t.replace(old, old + '\r\n                            <Setter Property="Visibility" Value="Visible" TargetName="SelectedLines"/>', 1)
    old = '<Setter Property="Background" Value="{DynamicResource DetailsViewItemIsMouseOverBackgroundBrush}" TargetName="Border"/>'
    assert t.count(old) == 1
    return t.replace(old, old + '\r\n                            <Setter Property="Visibility" Value="Visible" TargetName="HoverLines"/>', 1)

def no_action_play(t):
    """Play shows as a gray, disabled-looking "No Action" when an entry has nothing to run (Playnite Toolkit's converter)."""
    i = t.index('x:Key="PlayButton"')
    j = t.index('<Style.Triggers>', i) + len('<Style.Triggers>')
    trig = ('\r\n            <!-- Custom: nothing to run, so a grayed "No Action" that can\'t be clicked -->'
            '\r\n            <DataTrigger Binding="{Binding Game, Converter={PluginConverter Plugin=PlayniteToolkit, Converter=HasPlayActionConverter}, FallbackValue=True}" Value="False">'
            '\r\n                <Setter Property="IsHitTestVisible" Value="False" />'
            '\r\n                <Setter Property="Focusable" Value="False" />'
            '\r\n                <Setter Property="Foreground" Value="#8C8C8C" />'
            '\r\n                <Setter Property="Template">'
            '\r\n                    <Setter.Value>'
            '\r\n                        <ControlTemplate TargetType="{x:Type Button}">'
            '\r\n                            <Grid>'
            '\r\n                                <Border Background="#3A3A3A" BorderBrush="#4A4A4A" BorderThickness="1" CornerRadius="2,2,2,2" />'
            '\r\n                                <DockPanel HorizontalAlignment="Center" VerticalAlignment="Center" Margin="0,0,0,5">'
            '\r\n                                    <Viewbox Stretch="Uniform" Width="20" VerticalAlignment="Center" Margin="0,5,8,0">'
            '\r\n                                        <Canvas Width="256" Height="256">'
            '\r\n                                            <Path Fill="#6E6E6E" Data="M65.321 33.521c-11.274-6.615-20.342-1.471-20.342 11.52V210.96c0 12.989 9.068 18.135 20.342 11.521l137.244-82.348 c11.274-6.618 11.274-17.646 0-24.509L65.321 33.521z" />'
            '\r\n                                        </Canvas>'
            '\r\n                                    </Viewbox>'
            '\r\n                                    <ContentPresenter RecognizesAccessKey="True" VerticalAlignment="Center" />'
            '\r\n                                </DockPanel>'
            '\r\n                            </Grid>'
            '\r\n                        </ControlTemplate>'
            '\r\n                    </Setter.Value>'
            '\r\n                </Setter>'
            '\r\n                <Setter Property="Cursor" Value="Arrow" />'
            '\r\n                <Setter Property="ContentTemplate">'
            '\r\n                    <Setter.Value>'
            '\r\n                        <DataTemplate><TextBlock Text="No Action" /></DataTemplate>'
            '\r\n                    </Setter.Value>'
            '\r\n                </Setter>'
            '\r\n            </DataTrigger>')
    return t[:j] + trig + t[j:]


def run_for_apps(t):
    """Play says "Run" for apps (Playnite Toolkit 7.8 or newer). Only the word Play is replaced, so Install, Running and
    the like stay, and it has to come before the No Action trigger, which must still win (call this after no_action_play)."""
    i = t.index('x:Key="PlayButton"')
    j = t.index('<Style.Triggers>', i) + len('<Style.Triggers>')
    trig = ('\r\n            <!-- Custom: Run instead of Play for apps -->'
            '\r\n            <MultiDataTrigger>'
            '\r\n                <MultiDataTrigger.Conditions>'
            '\r\n                    <Condition Binding="{Binding Game, Converter={PluginConverter Plugin=PlayniteToolkit, Converter=IsAppConverter}, FallbackValue=False}" Value="True" />'
            '\r\n                    <Condition Binding="{Binding Content, RelativeSource={RelativeSource Self}}" Value="Play" />'
            '\r\n                </MultiDataTrigger.Conditions>'
            '\r\n                <Setter Property="ContentTemplate">'
            '\r\n                    <Setter.Value>'
            '\r\n                        <DataTemplate><TextBlock Text="Run" /></DataTemplate>'
            '\r\n                    </Setter.Value>'
            '\r\n                </Setter>'
            '\r\n            </MultiDataTrigger>')
    return t[:j] + trig + t[j:]


def random_picker(t):
    """Playnite's random game picker uses this style too, but its game is SelectedGame, not Game. A game that isn't
    installed gets the details page's blue Install look there; Run (apps) and No Action follow SelectedGame as well.
    The window sets its own MinWidth (110), so the width is set inside the templates."""
    i = t.index('x:Key="PlayButton"')
    end = t.index('</Style.Triggers>', i)
    block = t[i:end]
    # copies of the Run and No Action triggers for the picker
    a = block.index('<!-- Custom: Run instead of Play for apps -->')
    run = block[a:block.index('</MultiDataTrigger>', a) + len('</MultiDataTrigger>')]
    a = block.index('<!-- Custom: nothing to run')
    none = block[a:block.index('</DataTrigger>', a) + len('</DataTrigger>')]
    old = '<DataTrigger Binding="{Binding Game, Converter={PluginConverter Plugin=PlayniteToolkit, Converter=HasPlayActionConverter}, FallbackValue=True}" Value="False">'
    assert none.count(old) == 1 and none.count('<Grid>') == 1 and run.count('{Binding Game,') == 1
    none = none.replace(old, '<MultiDataTrigger>'
        '\r\n                <MultiDataTrigger.Conditions>'
        '\r\n                    <Condition Binding="{Binding SelectedGame, Converter={PluginConverter Plugin=PlayniteToolkit, Converter=HasPlayActionConverter}, FallbackValue=True}" Value="False" />'
        '\r\n                    <Condition Binding="{Binding SelectedGame.IsInstalled, FallbackValue=False}" Value="True" />'
        '\r\n                </MultiDataTrigger.Conditions>')
    none = none.replace('</DataTrigger>', '</MultiDataTrigger>').replace('<Grid>', '<Grid MinWidth="174.5">')
    run = run.replace('{Binding Game,', '{Binding SelectedGame,')
    # the Install look: the context button's template on this button, always with the download icon
    k = t.index('x:Key="ContextButton"')
    a = t.index('<ControlTemplate TargetType="{x:Type Button}">', k)
    tpl = t[a:t.index('</ControlTemplate>', a) + len('</ControlTemplate>')]
    tpl, n = re.subn(r'\s*<DataTrigger Binding="\{Binding Game\.IsInstalled\}" Value="True">.*?</DataTrigger>', '', tpl, flags=re.S)
    assert n == 1
    tpl, n = re.subn(r'<Viewbox Height="18"[^>]*x:Name="CloseIcon".*?</Viewbox>', '', tpl, flags=re.S)
    assert n == 1 and 'CloseIcon' not in tpl
    assert tpl.count('MinWidth="{TemplateBinding MinWidth}"') == 1
    tpl = tpl.replace('MinWidth="{TemplateBinding MinWidth}"', 'MinWidth="174.5"')
    install = ('<!-- Custom: random game picker, a game that is not installed -->'
        '\r\n            <DataTrigger Binding="{Binding SelectedGame.IsInstalled, FallbackValue=True}" Value="False">'
        '\r\n                <Setter Property="Template">'
        '\r\n                    <Setter.Value>'
        '\r\n                ' + tpl +
        '\r\n                    </Setter.Value>'
        '\r\n                </Setter>'
        '\r\n            </DataTrigger>')
    j = t.index('<Style.Triggers>', i) + len('<Style.Triggers>')
    nl = '\r\n            '
    t = t[:j] + nl + run.replace('<!-- Custom: Run', '<!-- Custom: random game picker, Run') + nl + none.replace('<!-- Custom: nothing', '<!-- Custom: random game picker, nothing') + nl + install + t[j:]
    # Play itself in the picker: the same width as on the details page
    old = '<Border x:Name="DefaultBorder" BorderBrush="{TemplateBinding BorderBrush}"'
    k = t.index(old, i)
    return t[:k] + old.replace('<Border ', '<Border MinWidth="174.5" ') + t[k + len(old):]


def no_dual_language(t):
    """The Toolkit renames old "Steam Guides (Dual Language)" links, so nothing needs that name any more."""
    t, n = re.subn(r'[ \t]*<DataTrigger Binding="\{Binding Name\}" Value="Steam Guides \(Dual Language\)">.*?</DataTrigger>\r?\n', '', t)
    assert n == 1, 'Dual Language line not found in Constants.xaml'
    return t


def toolkit_buttons(t):
    """Details page: Search and Set Image buttons from the Playnite Toolkit add-on, left of the pencil (Edit) button.
    The Toolkit supplies the buttons as custom elements (PlayniteToolkit_SearchButton, PlayniteToolkit_SetImageButton);
    without the add-on these two ContentControls stay empty and take no room."""
    nl = '\r\n' if '\r\n' in t else '\n'
    marker = '<!-- Custom: pencil button to open the Edit Game window -->'
    assert t.count(marker) == 1, 'pencil button marker not found in DetailsViewGameOverview.xaml'
    i = t.index(marker)
    ind = t[t.rfind('\n', 0, i) + 1:i]
    add = (marker.replace('pencil button to open the Edit Game window', 'Playnite Toolkit buttons (Search, Set Image); empty without the add-on') + nl
           + ind + '<ContentControl x:Name="PlayniteToolkit_SearchButton" Focusable="False" />' + nl
           + ind + '<ContentControl x:Name="PlayniteToolkit_SetImageButton" Focusable="False" />' + nl + ind)
    return t[:i] + add + t[i:]


# Material icon paths for the two Toolkit buttons (24 x 24)
SEARCH_PATH = ('M15.5,14h-0.79l-0.28-0.27C15.41,12.59,16,11.11,16,9.5C16,5.91,13.09,3,9.5,3S3,5.91,3,9.5S5.91,16,9.5,16'
               'c1.61,0,3.09-0.59,4.23-1.57l0.27,0.28v0.79l5,4.99L20.49,19L15.5,14z M9.5,14C7.01,14,5,11.99,5,9.5S7.01,5,9.5,5'
               'S14,7.01,14,9.5S11.99,14,9.5,14z')
IMAGE_PATH = ('M21,19V5c0-1.1-0.9-2-2-2H5C3.9,3,3,3.9,3,5v14c0,1.1,0.9,2,2,2h14C20.1,21,21,20.1,21,19z '
              'M8.5,13.5l2.5,3.01L14.5,12l4.5,6H5L8.5,13.5z')


def toolkit_button_styles(t):
    """DefaultControls/Button.xaml: two styles copied from the pencil button, with a search and a picture icon."""
    nl = '\r\n' if '\r\n' in t else '\n'
    start_marker = '<!-- Custom: pencil button that opens the Edit Game window -->'
    assert t.count(start_marker) == 1, 'pencil style marker not found in Button.xaml'
    a = t.index(start_marker)
    a = t.rfind('\n', 0, a) + 1
    e = t.index('</Style>', a) + len('</Style>')
    block = t[a:e]
    m = re.search(r'<Path Fill="#ffffff" Data="[^"]*"', block)
    assert m and block.count('x:Key="DetailsViewPencilButton"') == 1
    copies = ''
    for key, path, label in (('DetailsViewToolkitSearchButton', SEARCH_PATH, 'Search'),
                             ('DetailsViewToolkitImageButton', IMAGE_PATH, 'Set Image')):
        c = block.replace('x:Key="DetailsViewPencilButton"', 'x:Key="%s"' % key)
        c = c.replace(m.group(0), '<Path Fill="#ffffff" Data="%s"' % path)
        c = re.sub(r'<!-- Custom: pencil button that opens the Edit Game window -->',
                   '<!-- Custom: %s button (Playnite Toolkit) -->' % label, c)
        copies += nl + nl + c
    return t[:e] + copies + t[e:]


def buttons_by_name(t):
    """Play bar, both views: the round buttons (Search ... Favorite) move from the right end of the lower row, where they
    covered the achievements, to the right end of the game name's row. They stay when the name is hidden by a logo."""
    nl = '\r\n' if '\r\n' in t else '\n'
    hr = t.index('x:Name="HeaderRow"')
    open_tag = '<DockPanel DockPanel.Dock="Right" VerticalAlignment="Center" Margin="0,0,0,0">'
    a = t.index(open_tag, hr)
    e = t.index('</DockPanel>', a) + len('</DockPanel>')
    block = t[a:e]
    assert block.count('<DockPanel') == 1 and 'PART_ButtonMoreActions' in block and 'GameFavoriteToggleButton' in block
    ls = t.rindex('\n', 0, a) + 1
    t = t[:ls] + t[t.index('\n', e) + 1:]
    marker = '<!-- CUSTOM: game name as the top row of the Play bar -->'
    assert t.count(marker) == 1, 'name row not found'
    m = t.index(marker)
    ind = t[t.rindex('\n', 0, m) + 1:m]
    b = t.index('<Border DockPanel.Dock="Top"', m)
    # the end of the name's border: the one behind its text
    be = t.index('</Border>', t.index('<TextBlock Name="PART_TextDisplayName"', b)) + len('</Border>')
    name = t[b:be].replace('<Border DockPanel.Dock="Top"', '<Border', 1)
    block = block.replace(open_tag, '<DockPanel DockPanel.Dock="Right" VerticalAlignment="Top" Margin="10,2,0,4">', 1)
    row = ('<DockPanel DockPanel.Dock="Top">' + nl + ind + '<!-- CUSTOM: the round buttons, beside the name -->' + nl
           + ind + block + nl + ind + name + nl + ind + '</DockPanel>')
    return t[:b] + row + t[be:]


def app_gear(t):
    """Details view: the info button goes (the info panel stays on, its default), and the gear opens the Playnite Toolkit's
    window of an app instead of the game menu. The Toolkit (9.0) supplies that gear and shows it for apps only. Both of the
    theme's own buttons stay in the file, hidden, because Playnite and the info panel look for them by name."""
    a = t.index('<Button x:Name="PART_ButtonMoreActions"')
    e = t.index('/>', a) + 2
    ind = t[t.rindex('\n', 0, a) + 1:a]
    nl = '\r\n' if '\r\n' in t else '\n'
    old = t[a:e]
    assert 'DetailsViewEditButton' in old and 'Visibility' not in old
    t = (t[:a] + '<!-- CUSTOM: the gear, for apps only (Playnite Toolkit); the game menu button is hidden -->' + nl
         + ind + '<ContentControl x:Name="PlayniteToolkit_AppWindowButton" Focusable="False" />' + nl
         + ind + old[:-2] + ' Visibility="Collapsed"/>' + t[e:])
    info = '<ToggleButton Name="PanelToggleButton" '
    assert t.count(info) == 1, 'info button not found'
    return t.replace(info, info + 'Visibility="Collapsed" ')


def status_in_line(t):
    """Play bar: Completion Status's drop-down is higher than the plain values beside it, which pushed its label up. A hidden
    text in the values' own style now sets the height, with the drop-down centered on it, so the label is always in line."""
    nl = '\r\n' if '\r\n' in t else '\n'
    i = t.index('x:Name="ThemeExtras_SettableCompletionStatus">')
    a = t.rindex('<ContentControl ', 0, i)
    e = t.index('</ContentControl>', i) + len('</ContentControl>')
    ind = t[t.rindex('\n', 0, a) + 1:a]
    block = t[a:e].replace('<ContentControl ', '<ContentControl VerticalAlignment="Center" Margin="0,-20,0,-20" ', 1)
    return (t[:a] + '<!-- CUSTOM: as high as a plain value, so the label lines up with the others -->' + nl
            + ind + '<Grid Visibility="{Binding ElementName=ThemeExtras_SettableCompletionStatus, Path=Visibility}">' + nl
            + ind + '    <TextBlock Text="X" Visibility="Hidden" HorizontalAlignment="Left" Style="{DynamicResource HeaderTextBlock}"/>' + nl
            + ind + '    ' + block + nl + ind + '</Grid>' + t[e:])


# Line icons for the Play bar's values, 32 x 32, drawn like the theme's own clock (2 thick, round ends)
DRIVE_PATH = ('M4.5,18.5 L8.4,8.6 A2.6,2.6 0 0 1 10.8,7 H21.2 A2.6,2.6 0 0 1 23.6,8.6 L27.5,18.5 V23 A2.5,2.5 0 0 1 25,25.5 '
              'H7 A2.5,2.5 0 0 1 4.5,23 Z M4.5,18.5 H27.5 M22.6,22 H22.7 M18.4,22 H18.5')
CALENDAR_PATH = ('M7.5,7 H24.5 A2.5,2.5 0 0 1 27,9.5 V25 A2.5,2.5 0 0 1 24.5,27.5 H7.5 A2.5,2.5 0 0 1 5,25 V9.5 '
                 'A2.5,2.5 0 0 1 7.5,7 Z M5,13.5 H27 M11,4 V9 M21,4 V9 M11,18.3 H11.1 M16,18.3 H16.1 M21,18.3 H21.1 '
                 'M11,22.8 H11.1 M16,22.8 H16.1')
CLIPBOARD_PATH = ('M11.5,6.5 H8.5 A2.5,2.5 0 0 0 6,9 V25.5 A2.5,2.5 0 0 0 8.5,28 H23.5 A2.5,2.5 0 0 0 26,25.5 V9 '
                  'A2.5,2.5 0 0 0 23.5,6.5 H20.5 M11.5,4 H20.5 V9 H11.5 Z M11.5,18.5 L14.8,21.8 L20.8,14.8')


def value_icons(t):
    """Play bar: Install Size, Last Played and Completion Status get an icon too, like Time Played and Achievements."""
    nl = '\r\n' if '\r\n' in t else '\n'

    def icon(path, ind):
        return (ind + '<!-- CUSTOM: icon -->' + nl
                + ind + '<Viewbox Height="32" Margin="0,3,4,0">' + nl
                + ind + '    <Canvas Width="32" Height="32">' + nl
                + ind + '        <Path Stroke="{DynamicResource DetailsViewHeaderIconsFillBrush}" StrokeThickness="2" StrokeLineJoin="Round"'
                + ' StrokeStartLineCap="Round" StrokeEndLineCap="Round" Data="' + path + '"/>' + nl
                + ind + '    </Canvas>' + nl
                + ind + '</Viewbox>' + nl)

    for part, path, old, new in (('PART_ElemInstallSize', DRIVE_PATH, '30,0,0,0', '30,0,0,0'),
                                 ('PART_ElemLastPlayed', CALENDAR_PATH, '28,0,0,0', '30,0,0,0')):
        tag = '<DockPanel x:Name="%s" DockPanel.Dock="Left" VerticalAlignment="Center" Margin="%s">' % (part, old)
        assert t.count(tag) == 1, part + ' not found'
        t = t.replace(tag, tag.replace(old, new))
        k = t.index('\n', t.index('x:Name="%s"' % part)) + 1
        ind = re.match(r'[ \t]*', t[k:]).group(0)
        t = t[:k] + icon(path, ind) + t[k:]

    # Completion Status is a stack of label and value: that stack goes beside the icon, in the block that hides them both
    label = t.index('Content="{DynamicResource LOCCompletionStatus}"/>')
    k = t.rindex('\n', 0, label) + 1
    ind = re.match(r'[ \t]*', t[k:]).group(0)
    a = t.rindex('<StackPanel DockPanel.Dock="Left" VerticalAlignment="Center" Margin="34,0,0,0">', 0, k)
    e = t.index('</StackPanel>', k)
    e = t.rindex('\n', 0, e) + 1
    t = (t[:k] + icon(CLIPBOARD_PATH, ind) + ind + '<StackPanel HorizontalAlignment="Left" VerticalAlignment="Top" Margin="5,0,0,0">' + nl
         + t[k:e] + ind + '</StackPanel>' + nl + t[e:])
    return t[:a] + '<StackPanel Orientation="Horizontal"' + t[a + len('<StackPanel'):]


def build(out, version, border, band=False):
    with zipfile.ZipFile(BASE) as zin, zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as zout:
        for it in zin.infolist():
            data = zin.read(it.filename)
            if it.filename in ('Views/DetailsViewGameOverview.xaml', 'Views/GridViewGameOverview.xaml'):
                t = capped_fields_left(gallery(nomirror(data.decode('utf-8-sig'), band)))
                if it.filename == 'Views/DetailsViewGameOverview.xaml':
                    t = toolkit_buttons(t)
                t = value_icons(status_in_line(buttons_by_name(t)))
                if it.filename == 'Views/DetailsViewGameOverview.xaml':
                    t = app_gear(t)
                ET.fromstring(t)
                data = b'\xef\xbb\xbf' + t.encode('utf-8')
            elif it.filename == 'DefaultControls/Button.xaml':
                t = toolkit_button_styles(data.decode('utf-8-sig'))
                ET.fromstring(t)
                data = b'\xef\xbb\xbf' + t.encode('utf-8')
            elif it.filename == 'Views/LibraryDetailsView.xaml':
                t = list_scroll_trench(data.decode('utf-8-sig'))
                ET.fromstring(t)
                data = b'\xef\xbb\xbf' + t.encode('utf-8')
            elif it.filename == 'DerivedStyles/DetailsViewItemStyle.xaml':
                t = row_hover_lines(data.decode('utf-8-sig'))
                ET.fromstring(t)
                data = b'\xef\xbb\xbf' + t.encode('utf-8')
            elif it.filename == 'Constants.xaml':
                t = no_dual_language(files_by_address(data.decode('utf-8-sig')))
                ET.fromstring(t)
                data = b'\xef\xbb\xbf' + t.encode('utf-8')
            elif it.filename == 'DerivedStyles/DetailsViewItemTemplate.xaml':
                t = row_top_space(bold_list_names(no_hover_bounce(data.decode('utf-8-sig'))))
                ET.fromstring(t)
                data = b'\xef\xbb\xbf' + t.encode('utf-8')
            elif it.filename == 'DerivedStyles/PlayButton.xaml':
                t = random_picker(run_for_apps(no_action_play(data.decode('utf-8-sig'))))
                ET.fromstring(t)
                data = b'\xef\xbb\xbf' + t.encode('utf-8')
            elif it.filename == 'DerivedStyles/PropertyItemButton.xaml':
                t = file_link_icons(data.decode('utf-8-sig'))
                ET.fromstring(t)
                data = b'\xef\xbb\xbf' + t.encode('utf-8')
            elif it.filename == 'theme.yaml':
                t = data.decode('utf-8-sig')
                t = re.sub(r'(?m)^Version:.*$', 'Version: ' + version, t)
                # Own Id + name: a separate theme, so Playnite never offers Helium updates for it and an
                # official Helium update installs into Helium's own folder instead of over this one.
                t = re.sub(r'(?m)^Id:.*$', 'Id: ' + MY_ID, t)
                t = re.sub(r'(?m)^Name:.*$', 'Name: ' + MY_NAME, t)
                data = t.encode('utf-8')
            zout.writestr(it, data)
        if border:
            ET.fromstring(SCROLL.lstrip('﻿'))
            zout.writestr('DerivedStyles/DetailsScrollViewer.xaml', SCROLL.encode('utf-8'))

# My theme's own identity (Helium's Id is b46f5ca0-be71-4398-b924-216c7c20efdd; Pastel sets its own in recolor_pastel.py).
MY_ID = 'd16aec2d-1fae-403c-939c-3c731e991b21'
MY_NAME = 'Helium Tweaked'

variants = [('title in play bar', '1.71.5.48', True, True)]
for label, ver, border, band in variants:
    mine = OUTDIR + f'{MY_NAME}.pthm'
    build(mine, ver, border, band)
    pastel = OUTDIR + f'{MY_NAME} (Pastel).pthm'
    src = open(os.path.join(HERE, 'recolor_pastel.py')).read()
    src, n1 = re.subn(r"(?m)^SRC=.*$", lambda m: f"SRC={mine!r}", src)
    src, n2 = re.subn(r"(?m)^OUT=.*$", lambda m: f"OUT={pastel!r}", src)
    assert n1 == 1 and n2 == 1, 'SRC/OUT lines not found in recolor_pastel.py'
    exec(compile(src, 'recolor', 'exec'), {})
    print('built', label)

# Pastel accent buttons: the recolor turns the original blue accent gradient (#399AEC/#2A71D8/#235ECF, hover
# #47BDFE/#3794EA/#3081E0) into near-white pinks; map those to a deeper orchid so white text/icons stay readable.
ACCENT_MAP = [(b'#E4B4D5', b'#B36FA6'), (b'#E0B4CE', b'#9E6094'), (b'#DFB2CC', b'#8E5183'),
              (b'#E9B4DB', b'#C47FB7'), (b'#E4B4D4', b'#B06FA4'), (b'#E1B4D1', b'#A26398')]

# Pastel: the recolor compresses darks, so give its scrollbar column a deliberately deeper plum.
import shutil
for p in [OUTDIR + f'{MY_NAME} (Pastel).pthm']:
  tmp = p + '.tmp'
  with zipfile.ZipFile(p) as zin, zipfile.ZipFile(tmp, 'w', zipfile.ZIP_DEFLATED) as zout:
    for it in zin.infolist():
        d = zin.read(it.filename)
        import re as _re
        if it.filename == 'DerivedStyles/DetailsScrollViewer.xaml':
            stops = iter([b'#2C1A31', b'#47304E', b'#2C1A31'])
            d = _re.sub(rb'(<GradientStop Color=")#[0-9A-Fa-f]{6}', lambda m: m.group(1) + next(stops), d)
            d = _re.sub(rb'BorderBrush="#[0-9A-Fa-f]{6}"', b'BorderBrush="#1F1124"', d, count=1)
        elif it.filename in ('DerivedStyles/PlayButton.xaml', 'Views/TopPanel.xaml'):
            # Same accent fix as the buttons in Constants.xaml: the Play bar's context button and the
            # "filter active" button in the top bar were light pink behind white icons.
            for old, new in ACCENT_MAP:
                d = _re.sub(rb'(?i)' + old, new, d)
            if it.filename == 'Views/TopPanel.xaml':
                d, n = _re.subn(rb'(<Setter Property="Background" Value=")#E8AFD5(" />)', rb'\g<1>#9E6094\g<2>', d)
                assert n == 1, 'filter-active colour not found'
        elif it.filename == 'Views/LibraryDetailsView.xaml':
            for name in (b'x:Name="ListTrenchLeft"', b'x:Name="ListTrench"'):
                k = d.index(name); e = d.index(b'</LinearGradientBrush>', k)
                stops = iter([b'#2C1A31', b'#47304E', b'#2C1A31'])
                blk = _re.sub(rb'(<GradientStop Color=")#[0-9A-Fa-f]{6}', lambda m: m.group(1) + next(stops), d[k:e])
                blk = _re.sub(rb'BorderBrush="#[0-9A-Fa-f]{6}"', b'BorderBrush="#1F1124"', blk, count=1)
                d = d[:k] + blk + d[e:]
        elif it.filename == 'Constants.xaml':
            for old, new in ACCENT_MAP:
                d = _re.sub(rb'(?i)' + old, new, d)
            # Pop-up menus, tooltips and the calendar: lift them off the window like the regular theme does
            # (the recolor left them almost the same colour as the window).
            k = d.index(b'x:Key="PopupBackgroundBrush"'); e = d.index(b'</RadialGradientBrush>', k)
            stops = iter([b'#6C4F71', b'#6C4F71', b'#64496A'])
            blk2 = _re.sub(rb'(<GradientStop Color=")#[0-9A-Fa-f]{6}', lambda m: m.group(1) + next(stops), d[k:e])
            assert blk2 != d[k:e]
            d = d[:k] + blk2 + d[e:]
            k = d.index(b'x:Key="LinksContainerBackgroundBrush"'); e = d.index(b'</RadialGradientBrush>', k)
            blk = d[k:e]
            stops = iter([b'#26A07AA6', b'#1F906C96'])
            blk2 = _re.sub(rb'(<GradientStop Color=")#[0-9A-Fa-f]{8}', lambda m: m.group(1) + next(stops), blk)
            assert blk2 != blk
            d = d[:k] + blk2 + d[e:]
            # Input boxes: the recolor made their 60% dark fill almost the same as the window; use a deep plum instead.
            d, n = _re.subn(rb'(<Color x:Key="ControlBackgroundColorDark">)#[0-9A-Fa-f]{8}', rb'\g<1>#99281A2C', d)
            assert n == 1
            # Accent buttons (e.g. Download Metadata / Description Editor): the recolor turned the blue gradient
            # into a very light pink that white text can't be read on. Use a deeper orchid like the original's depth.
            for key, cols in [(b'ButtonBackgroundBrush', [b'#B36FA6', b'#9E6094', b'#8E5183']),
                              (b'ButtonIsMouseOverBackgroundBrush', [b'#C47FB7', b'#B06FA4', b'#A26398'])]:
                k = d.index(b'x:Key="' + key + b'"'); e = d.index(b'</LinearGradientBrush>', k)
                stops = iter(cols)
                blk2 = _re.sub(rb'(<GradientStop Color=")#[0-9A-Fa-f]{6}', lambda m: m.group(1) + next(stops), d[k:e])
                d = d[:k] + blk2 + d[e:]
        zout.writestr(it, d)
  shutil.move(tmp, p)
