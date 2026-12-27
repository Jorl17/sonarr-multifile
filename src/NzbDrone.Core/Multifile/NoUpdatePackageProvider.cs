using System;
using System.Collections.Generic;
using NzbDrone.Core.Update;

namespace NzbDrone.Core.Multifile
{
    /// <summary>
    /// Finds no updates, because an official update would replace this modified build
    /// with one that does not protect kept files.
    /// </summary>
    public class NoUpdatePackageProvider : IUpdatePackageProvider
    {
        public UpdatePackage GetLatestUpdate(string branch, Version currentVersion)
        {
            return null;
        }

        public List<UpdatePackage> GetRecentUpdates(string branch, Version currentVersion, Version previousVersion = null)
        {
            return new List<UpdatePackage>();
        }
    }
}
