using System;

using System.Windows;

using System.Windows.Controls;

using System.Windows.Media;
using System.Windows.Media.Animation;



namespace AtolyeChat;



public static class ControlStyles

{

    public static Style RoundedButtonStyle(double cornerRadius = 8)

    {

        var style = new Style(typeof(Button));

        style.Setters.Add(new Setter(Control.SnapsToDevicePixelsProperty, true));

        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));

        style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));

        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 4, 8, 4)));



        var template = new ControlTemplate(typeof(Button));



        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.Name = "BtnBorder";
        borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        borderFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(cornerRadius));

        var layers = new FrameworkElementFactory(typeof(Grid));
        FrameworkElementFactory FeedbackLayer(string name)
        {
            var layer = new FrameworkElementFactory(typeof(Border));
            layer.Name = name;
            layer.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.ForegroundProperty));
            layer.SetValue(Border.CornerRadiusProperty, new CornerRadius(cornerRadius));
            layer.SetValue(UIElement.IsHitTestVisibleProperty, false);
            layer.SetValue(UIElement.OpacityProperty, 0.0);
            return layer;
        }
        layers.AppendChild(FeedbackLayer("HoverLayer"));
        layers.AppendChild(FeedbackLayer("PressLayer"));

        var contentPresenter = new FrameworkElementFactory(typeof(ContentPresenter));
        contentPresenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        contentPresenter.SetValue(FrameworkElement.VerticalAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
        contentPresenter.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
        contentPresenter.SetValue(ContentPresenter.RecognizesAccessKeyProperty, false);
        layers.AppendChild(contentPresenter);
        borderFactory.AppendChild(layers);
        template.VisualTree = borderFactory;

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        if (SystemParameters.ClientAreaAnimation)
        {
            BeginStoryboard HoverFeedback(double opacity)
            {
                var animation = new DoubleAnimation { To = opacity, Duration = TimeSpan.FromMilliseconds(130) };
                Storyboard.SetTargetName(animation, "HoverLayer");
                Storyboard.SetTargetProperty(animation, new PropertyPath(UIElement.OpacityProperty));
                var storyboard = new Storyboard();
                storyboard.Children.Add(animation);
                return new BeginStoryboard { Storyboard = storyboard };
            }
            hoverTrigger.EnterActions.Add(HoverFeedback(0.08));
            hoverTrigger.ExitActions.Add(HoverFeedback(0));
        }
        else
            hoverTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.08, "HoverLayer"));
        template.Triggers.Add(hoverTrigger);

        var pressedTrigger = new Trigger { Property = Button.IsPressedProperty, Value = true };
        pressedTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.10, "PressLayer"));
        template.Triggers.Add(pressedTrigger);

        var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };

        disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));

        template.Triggers.Add(disabledTrigger);



        style.Setters.Add(new Setter(Control.TemplateProperty, template));

        return style;

    }



    public static Style TextBoxStyle()

    {

        var style = new Style(typeof(TextBox));

        style.Setters.Add(new Setter(Control.SnapsToDevicePixelsProperty, true));

        style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));



        var template = new ControlTemplate(typeof(TextBox));

        var scrollViewer = new FrameworkElementFactory(typeof(ScrollViewer));

        scrollViewer.Name = "PART_ContentHost";

        scrollViewer.SetValue(FrameworkElement.FocusableProperty, false);

        scrollViewer.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

        scrollViewer.SetValue(Control.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));



        template.VisualTree = scrollViewer;

        style.Setters.Add(new Setter(Control.TemplateProperty, template));

        return style;

    }



    public static Style PasswordBoxStyle()

    {

        var style = new Style(typeof(PasswordBox));

        style.Setters.Add(new Setter(Control.SnapsToDevicePixelsProperty, true));

        style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));



        var template = new ControlTemplate(typeof(PasswordBox));

        var scrollViewer = new FrameworkElementFactory(typeof(ScrollViewer));

        scrollViewer.Name = "PART_ContentHost";

        scrollViewer.SetValue(FrameworkElement.FocusableProperty, false);

        scrollViewer.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

        scrollViewer.SetValue(Control.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));



        template.VisualTree = scrollViewer;

        style.Setters.Add(new Setter(Control.TemplateProperty, template));

        return style;

    }

}