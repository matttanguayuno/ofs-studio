using System.Windows.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace OfsStudio.ViewModels;

/// <summary>A sample factory shown as a picture on the start page.</summary>
[Microsoft.UI.Xaml.Data.Bindable]
public sealed class SampleCard(string id, string title, string description, ICommand open)
{
    public string Id { get; } = id;

    public string Title { get; } = title;

    public string Description { get; } = description;

    public ImageSource Thumbnail { get; } = new BitmapImage(new Uri($"ms-appx:///Assets/Samples/{id}.png"));

    public ICommand Open { get; } = open;
}
