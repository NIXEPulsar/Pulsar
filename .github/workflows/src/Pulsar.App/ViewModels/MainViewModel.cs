using System.Windows.Input;

namespace Pulsar.App.ViewModels;

public sealed class MainViewModel : ViewModelBase
{
    private PageViewModel _currentPage;

    public MainViewModel()
    {
        Pages = PageCatalog.CreateAll();
        _currentPage = Pages[0];
        _currentPage.IsSelected = true;
        NavigateCommand = new RelayCommand(p =>
        {
            if (p is PageViewModel page) CurrentPage = page;
        });
    }

    public IReadOnlyList<PageViewModel> Pages { get; }

    public PageViewModel CurrentPage
    {
        get => _currentPage;
        private set
        {
            var previous = _currentPage;
            if (!Set(ref _currentPage, value)) return;
            previous.IsSelected = false;
            value.IsSelected = true;
        }
    }

    public ICommand NavigateCommand { get; }
}
