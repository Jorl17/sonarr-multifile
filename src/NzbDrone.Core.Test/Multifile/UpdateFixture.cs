using System.Collections.Generic;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Multifile;
using NzbDrone.Core.Update;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    [TestFixture]
    [NonParallelizable]
    public class UpdateFixture : TestBase
    {
        [Test]
        public void should_never_offer_an_official_update()
        {
            using var app = new MultifileTestApp(TempFolder);

            app.Get<IEnumerable<IUpdatePackageProvider>>().Should().ContainSingle().Which.Should().BeOfType<NoUpdatePackageProvider>();
        }
    }
}
