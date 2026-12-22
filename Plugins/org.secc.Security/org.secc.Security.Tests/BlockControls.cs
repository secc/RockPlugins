// <copyright>
// Copyright Southeast Christian Church
//
// Licensed under the  Southeast Christian Church License (the "License");
// you may not use this file except in compliance with the License.
// A copy of the License should be included with this file.
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.
// </copyright>
//
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Web.UI;
using System.Web.UI.WebControls;
using Rock.Model;
using Rock.Web.Cache;
using Rock.Web.UI.Controls;

namespace RockWeb.Plugins.org_secc.Security
{
    /// <summary>
    /// Test build only. RockWeb generates these control fields from ChurchOnlineRedirect.ascx; this
    /// partial declares them so the code-behind compiles in the test project. It also supplies the
    /// administrator check, which a block outside a page doesn't have.
    /// </summary>
    public partial class ChurchOnlineRedirect
    {
        protected UpdatePanel upnlContent;
        protected NotificationBox nbAdminRedirect;

        /// <summary>
        /// Gives the block a BlockCache holding these settings, so every way of reading them sees them.
        /// </summary>
        internal void UseTestSettings( IDictionary<string, string> settings )
        {
            SetBlock( null, TestBlockCache.Create( settings ), false, true );
        }

        /// <summary>
        /// Stands in for RockBlock.IsUserAuthorized. The tests run as an administrator, so the block
        /// shows the notice instead of redirecting.
        /// </summary>
        public new bool IsUserAuthorized( string action )
        {
            return true;
        }

        /// <summary>
        /// Creates the notice the block writes to.
        /// </summary>
        internal void CreateControls()
        {
            nbAdminRedirect = new NotificationBox { Visible = false };
        }

        /// <summary>
        /// The text of the administrator notice.
        /// </summary>
        internal string AdminNoticeText => nbAdminRedirect.Text;
    }

    /// <summary>
    /// Test build only. RockWeb generates these control fields from WellrightRedirect.ascx; this
    /// partial declares them so the code-behind compiles in the test project. It also supplies the
    /// current person, the certificate file and the response, which a block outside a page and
    /// without a database doesn't have, and records which settings the block reads.
    /// </summary>
    public partial class WellrightRedirect
    {
        protected Literal ltDebug;
        protected LinkButton btnPost;

        /// <summary>
        /// Gives the block a BlockCache holding these settings, so every way of reading them sees them.
        /// </summary>
        internal void UseTestSettings( IDictionary<string, string> settings )
        {
            SetBlock( null, TestBlockCache.Create( settings ), false, true );
        }

        /// <summary>
        /// Every setting key the block reads, in order.
        /// </summary>
        internal List<string> TestSettingReads { get; } = new List<string>();

        /// <summary>
        /// The person the test signs in as.
        /// </summary>
        internal Person TestPerson { get; set; }

        /// <summary>
        /// The binary files the stand-in BinaryFileService returns, by Guid.
        /// </summary>
        internal static Dictionary<Guid, BinaryFile> TestBinaryFiles { get; } = new Dictionary<Guid, BinaryFile>();

        /// <summary>
        /// Records the read, then reads the setting the way RockBlock does.
        /// </summary>
        public new string GetAttributeValue( string key )
        {
            TestSettingReads.Add( key );
            return base.GetAttributeValue( key );
        }

        /// <summary>
        /// Records the read, then reads the setting the way RockBlock does.
        /// </summary>
        public new List<string> GetAttributeValues( string key )
        {
            TestSettingReads.Add( key );
            return base.GetAttributeValues( key );
        }

        /// <summary>
        /// Stands in for RockBlock.CurrentPerson.
        /// </summary>
        public new Person CurrentPerson => TestPerson;

        /// <summary>
        /// Creates the debug literal the block writes to.
        /// </summary>
        internal void CreateControls()
        {
            ltDebug = new Literal();
        }

        /// <summary>
        /// The text of the debug view.
        /// </summary>
        internal string DebugText => ltDebug.Text;

        /// <summary>
        /// What the block writes to the response.
        /// </summary>
        internal TestResponse TestResponseOutput { get; } = new TestResponse();

        /// <summary>
        /// Stands in for the page's HttpResponse.
        /// </summary>
        internal new TestResponse Response => TestResponseOutput;

        /// <summary>
        /// Stands in for HttpResponse: keeps what is written.
        /// </summary>
        internal class TestResponse
        {
            internal StringBuilder Output { get; } = new StringBuilder();

            public void Clear()
            {
                Output.Clear();
            }

            public void Write( string text )
            {
                Output.Append( text );
            }

            public void End()
            {
            }
        }

        /// <summary>
        /// Stands in for Rock.Data.RockContext; the block only passes it to BinaryFileService.
        /// </summary>
        private class RockContext
        {
        }

        /// <summary>
        /// Stands in for Rock.Model.BinaryFileService: returns the test's unsaved binary files.
        /// </summary>
        private class BinaryFileService
        {
            public BinaryFileService( RockContext rockContext )
            {
            }

            public BinaryFile Get( Guid guid )
            {
                BinaryFile binaryFile;
                return TestBinaryFiles.TryGetValue( guid, out binaryFile ) ? binaryFile : null;
            }
        }
    }

    /// <summary>
    /// Test build only: a BlockCache that holds the given block settings and needs no database.
    /// </summary>
    internal static class TestBlockCache
    {
        internal static BlockCache Create( IDictionary<string, string> settings )
        {
            return new BlockCache
            {
                AttributeValues = settings.ToDictionary( s => s.Key, s => new AttributeValueCache { Value = s.Value } )
            };
        }
    }
}
