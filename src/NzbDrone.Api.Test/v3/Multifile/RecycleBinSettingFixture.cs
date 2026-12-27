using System.Collections.Generic;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Multifile;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Test.Common;
using Sonarr.Api.V3.Config;

namespace NzbDrone.Api.Test.v3.Multifile
{
    [TestFixture]
    public class RecycleBinSettingFixture : TestBase<MediaManagementConfigController>
    {
        private const string RecycleBin = "/recycle bin";

        [SetUp]
        public void SetUp()
        {
            Mocker.GetMock<IConfigService>().SetupGet(c => c.RecycleBin).Returns(RecycleBin);
        }

        [TestCase(RecycleBin)]
        [TestCase("")]
        public void should_not_accept_an_emptied_folder_when_no_new_path_is_saved(string path)
        {
            Subject.SaveConfig(new MediaManagementConfigResource { RecycleBin = path });

            Mocker.GetMock<IRecycleBinPaths>().Verify(p => p.Confirm(It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void should_not_save_a_path_that_is_refused()
        {
            Mocker.GetMock<IRecycleBinPaths>().Setup(p => p.Confirm("/other")).Throws(new MultifileConflictException("refused"));

            Assert.Throws<MultifileConflictException>(() => Subject.SaveConfig(new MediaManagementConfigResource { RecycleBin = "/other" }));

            Mocker.GetMock<IConfigService>().Verify(c => c.SaveConfigDictionary(It.IsAny<Dictionary<string, object>>()), Times.Never());
        }
    }
}
