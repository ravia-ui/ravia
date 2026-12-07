namespace Ravia.A2Ui;

/// <summary>
/// Maps A2UI v1.0 Basic Catalog semantic icon names to Ravia's built-in curated <see cref="RaviaIcon"/> glyphs.
/// </summary>
public static class A2UiIconMap
{
    private static readonly Dictionary<string, RaviaIcon> s_map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["accountCircle"] = RaviaIcon.Settings,
        ["add"] = RaviaIcon.Plus,
        ["plus"] = RaviaIcon.Plus,
        ["minus"] = RaviaIcon.Minus,
        ["remove"] = RaviaIcon.Minus,
        ["arrowBack"] = RaviaIcon.ArrowLeft,
        ["arrowLeft"] = RaviaIcon.ArrowLeft,
        ["arrowForward"] = RaviaIcon.ArrowRight,
        ["arrowRight"] = RaviaIcon.ArrowRight,
        ["arrowUp"] = RaviaIcon.ArrowUp,
        ["arrowDown"] = RaviaIcon.ArrowDown,
        ["chevronLeft"] = RaviaIcon.ChevronLeft,
        ["chevronRight"] = RaviaIcon.ChevronRight,
        ["chevronUp"] = RaviaIcon.ChevronUp,
        ["chevronDown"] = RaviaIcon.ChevronDown,
        ["expandMore"] = RaviaIcon.ChevronDown,
        ["expandLess"] = RaviaIcon.ChevronUp,
        ["bookmark"] = RaviaIcon.Bookmark,
        ["calendar"] = RaviaIcon.Calendar,
        ["calendarToday"] = RaviaIcon.Calendar,
        ["event"] = RaviaIcon.Calendar,
        ["camera"] = RaviaIcon.Camera,
        ["photoCamera"] = RaviaIcon.Camera,
        ["check"] = RaviaIcon.Check,
        ["checkCircle"] = RaviaIcon.CheckCircle,
        ["clock"] = RaviaIcon.Clock,
        ["schedule"] = RaviaIcon.Clock,
        ["close"] = RaviaIcon.Close,
        ["copy"] = RaviaIcon.Copy,
        ["delete"] = RaviaIcon.Trash,
        ["trash"] = RaviaIcon.Trash,
        ["download"] = RaviaIcon.Download,
        ["edit"] = RaviaIcon.Edit,
        ["error"] = RaviaIcon.Error,
        ["externalLink"] = RaviaIcon.ExternalLink,
        ["openInNew"] = RaviaIcon.ExternalLink,
        ["eye"] = RaviaIcon.Eye,
        ["visibility"] = RaviaIcon.Eye,
        ["visibilityOff"] = RaviaIcon.EyeOff,
        ["favorite"] = RaviaIcon.Heart,
        ["heart"] = RaviaIcon.Heart,
        ["file"] = RaviaIcon.File,
        ["filter"] = RaviaIcon.Filter,
        ["folder"] = RaviaIcon.Folder,
        ["grid"] = RaviaIcon.Grid,
        ["help"] = RaviaIcon.HelpCircle,
        ["helpCircle"] = RaviaIcon.HelpCircle,
        ["home"] = RaviaIcon.Home,
        ["image"] = RaviaIcon.Image,
        ["photo"] = RaviaIcon.Image,
        ["info"] = RaviaIcon.Info,
        ["locationOn"] = RaviaIcon.MapPin,
        ["mapPin"] = RaviaIcon.MapPin,
        ["lock"] = RaviaIcon.Lock,
        ["lockOpen"] = RaviaIcon.Unlock,
        ["unlock"] = RaviaIcon.Unlock,
        ["menu"] = RaviaIcon.Menu,
        ["moreHoriz"] = RaviaIcon.MoreHorizontal,
        ["moreVert"] = RaviaIcon.MoreVertical,
        ["notifications"] = RaviaIcon.Bell,
        ["bell"] = RaviaIcon.Bell,
        ["pause"] = RaviaIcon.Pause,
        ["play"] = RaviaIcon.Play,
        ["playArrow"] = RaviaIcon.Play,
        ["redo"] = RaviaIcon.Redo,
        ["refresh"] = RaviaIcon.Refresh,
        ["save"] = RaviaIcon.Save,
        ["search"] = RaviaIcon.Search,
        ["settings"] = RaviaIcon.Settings,
        ["share"] = RaviaIcon.Share,
        ["sidebar"] = RaviaIcon.Sidebar,
        ["sliders"] = RaviaIcon.Sliders,
        ["tune"] = RaviaIcon.Sliders,
        ["sort"] = RaviaIcon.Sort,
        ["star"] = RaviaIcon.Star,
        ["undo"] = RaviaIcon.Undo,
        ["upload"] = RaviaIcon.Upload,
        ["warning"] = RaviaIcon.Warning,
    };

    /// <summary>Resolves an A2UI icon identifier to a <see cref="RaviaIcon"/> (falling back to <see cref="RaviaIcon.Info"/>).</summary>
    public static RaviaIcon Resolve(string? name)
    {
        if (!string.IsNullOrWhiteSpace(name) && s_map.TryGetValue(name.Trim(), out RaviaIcon icon))
        {
            return icon;
        }

        return RaviaIcon.Info;
    }
}
