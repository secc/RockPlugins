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
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Web.Http;
using System.Web.Http.Results;
using org.secc.Rest.Controllers;
using Rock.Data;
using Rock.Model;
using Rock.Rest.Filters;
using Rock.Security;
using Xunit;
using Authorization = Rock.Security.Authorization;

namespace org.secc.Rest.Tests
{
    /// <summary>
    /// ROCK-9641: the endpoint that says which records a caller may view. The controller runs with a
    /// replaced caller and record load, so nothing here reaches the database.
    /// </summary>
    public class RecordAccessTests
    {
        private static readonly Person Caller = new Person { Id = 7171 };

        /// <summary>A group with a fixed answer that records what it was asked.</summary>
        private class TestGroup : Group
        {
            public System.Action OnCheck { get; set; }

            public bool CanView { get; set; }

            public string AskedAction { get; private set; }

            public Person AskedPerson { get; private set; }

            public override bool IsAuthorized( string action, Person person )
            {
                OnCheck?.Invoke();
                AskedAction = action;
                AskedPerson = person;
                return CanView;
            }
        }

        private class TestContext : RockContext
        {
            public TestContext() : base( "name=UnusedByTheseTests" )
            {
            }

            public bool Disposed { get; private set; }

            protected override void Dispose( bool disposing )
            {
                Disposed = true;
                base.Dispose( disposing );
            }
        }

        private class TestController : RecordAccessController
        {
            private readonly Person _person;
            private readonly List<TestGroup> _groups;

            public TestController( Person person, params TestGroup[] groups )
            {
                _person = person;
                _groups = groups.ToList();
                Configuration = new HttpConfiguration();
                Request = new HttpRequestMessage();
            }

            public bool Loaded { get; private set; }

            protected override Person GetPerson() => _person;

            public TestContext RecordContext { get; private set; }

            protected override RockContext CreateRockContext()
            {
                RecordContext = new TestContext();
                return RecordContext;
            }

            // Unsupported types still go to the real method, which answers without the database.
            protected override List<ISecured> LoadRecords( RockContext rockContext, string entityType, List<int> ids )
            {
                if ( entityType != "Group" )
                {
                    return base.LoadRecords( rockContext, entityType, ids );
                }

                Assert.Same( RecordContext, rockContext );
                Loaded = true;
                return _groups.Where( g => ids.Contains( g.Id ) ).Cast<ISecured>().ToList();
            }
        }

        private static List<int> ViewableIds( IHttpActionResult result )
        {
            return Assert.IsType<OkNegotiatedContentResult<RecordAccessResult>>( result ).Content.ViewableIds;
        }

        [Fact]
        public void ReturnsOnlyTheRecordsTheCallerMayView()
        {
            var visible = new TestGroup { Id = 3, CanView = true };
            var hidden = new TestGroup { Id = 2, CanView = false };
            var alsoVisible = new TestGroup { Id = 1, CanView = true };

            var result = new TestController( Caller, visible, hidden, alsoVisible ).GetViewableIds( "Group", "3,2,1" );

            Assert.Equal( new[] { 1, 3 }, ViewableIds( result ) );
        }

        [Fact]
        public void KeepsContextOpenThroughAuthorizationThenDisposesIt()
        {
            var group = new TestGroup { Id = 1, CanView = true };
            var controller = new TestController( Caller, group );
            group.OnCheck = () => Assert.False( controller.RecordContext.Disposed );

            Assert.Single( ViewableIds( controller.GetViewableIds( "Group", "1" ) ) );
            Assert.True( controller.RecordContext.Disposed );
        }

        [Fact]
        public void ChecksViewForTheCaller()
        {
            var group = new TestGroup { Id = 1 };

            new TestController( Caller, group ).GetViewableIds( "Group", "1" );

            Assert.Equal( Authorization.VIEW, group.AskedAction );
            Assert.Same( Caller, group.AskedPerson );
        }

        [Fact]
        public void AMissingRecordLooksTheSameAsAHiddenOne()
        {
            var hidden = new TestController( Caller, new TestGroup { Id = 1, CanView = false } ).GetViewableIds( "Group", "1" );
            var missing = new TestController( Caller ).GetViewableIds( "Group", "1" );

            Assert.Empty( ViewableIds( hidden ) );
            Assert.Empty( ViewableIds( missing ) );
        }

        [Fact]
        public void NoCallerIsUnauthorizedAndLoadsNothing()
        {
            var controller = new TestController( null, new TestGroup { Id = 1, CanView = true } );

            Assert.IsType<UnauthorizedResult>( controller.GetViewableIds( "Group", "1" ) );
            Assert.False( controller.Loaded );
        }

        [Theory]
        [InlineData( "Person" )]
        [InlineData( "FinancialTransaction" )]
        [InlineData( "" )]
        [InlineData( null )]
        public void AnUnsupportedEntityTypeIsABadRequest( string entityType )
        {
            Assert.IsType<BadRequestErrorMessageResult>( new TestController( Caller ).GetViewableIds( entityType, "1" ) );
        }

        [Theory]
        [InlineData( null )]
        [InlineData( "" )]
        [InlineData( " " )]
        [InlineData( "abc" )]
        [InlineData( "1,abc" )]
        [InlineData( "1,,2" )]
        [InlineData( "0" )]
        [InlineData( "-1" )]
        public void BadIdsAreABadRequestAndLoadNothing( string ids )
        {
            var controller = new TestController( Caller );

            Assert.IsType<BadRequestErrorMessageResult>( controller.GetViewableIds( "Group", ids ) );
            Assert.False( controller.Loaded );
        }

        [Fact]
        public void IdsMayHaveSpacesAndRepeats()
        {
            Assert.True( RecordAccessController.TryParseIds( "5, 6,5", out var ids ) );
            Assert.Equal( new[] { 5, 6 }, ids.OrderBy( id => id ) );
        }

        [Fact]
        public void TheIdLimitCountsDifferentIds()
        {
            var atLimit = string.Join( ",", Enumerable.Range( 1, RecordAccessController.MaxIds ) );

            Assert.True( RecordAccessController.TryParseIds( atLimit + ",1", out var ids ) );
            Assert.Equal( RecordAccessController.MaxIds, ids.Count );
            Assert.False( RecordAccessController.TryParseIds( atLimit + "," + ( RecordAccessController.MaxIds + 1 ), out _ ) );
        }

        [Fact]
        public void TheActionRequiresRockRestSecurity()
        {
            var action = typeof( RecordAccessController ).GetMethod( nameof( RecordAccessController.GetViewableIds ) );

            Assert.NotEmpty( action.GetCustomAttributes( typeof( AuthenticateAttribute ), true ) );
            Assert.NotEmpty( action.GetCustomAttributes( typeof( SecuredAttribute ), true ) );
        }
    }
}
