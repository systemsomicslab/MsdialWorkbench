namespace CompMs.App.Msdial.Model.Service
{
    /// <summary>Says that a project has been saved, so that the window can show it for a moment.</summary>
    internal sealed class ProjectSavedNotice
    {
        public ProjectSavedNotice(string projectName) {
            ProjectName = projectName;
        }

        public string ProjectName { get; }
    }
}
