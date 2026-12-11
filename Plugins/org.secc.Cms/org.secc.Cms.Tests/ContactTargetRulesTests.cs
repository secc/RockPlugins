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
using org.secc.Cms.Utility;
using Xunit;

namespace org.secc.Cms.Tests
{
    /// <summary>
    /// ContactTargetRules.IsGroupReachable and ContactTargetRules.IsListingReachable.
    /// </summary>
    public class ContactTargetRulesTests
    {
        [Theory]
        [InlineData( true, false )]
        [InlineData( false, true )]
        [InlineData( true, true )]
        public void IsGroupReachable_ActivePublicGroupWithListingOrAllowedType( bool hasActiveListing, bool groupTypeAllowed )
        {
            Assert.True( ContactTargetRules.IsGroupReachable( isActive: true, isArchived: false, isPublic: true, hasActiveListing, groupTypeAllowed ) );
        }

        [Fact]
        public void IsGroupReachable_NoListingAndTypeNotAllowed()
        {
            Assert.False( ContactTargetRules.IsGroupReachable( isActive: true, isArchived: false, isPublic: true, hasActiveListing: false, groupTypeAllowed: false ) );
        }

        // Each group flag fails the rule on its own, with a listing and with only the type allowed.
        [Theory]
        [InlineData( false, false, true, true, false )]
        [InlineData( true, true, true, true, false )]
        [InlineData( true, false, false, true, false )]
        [InlineData( false, false, true, false, true )]
        [InlineData( true, true, true, false, true )]
        [InlineData( true, false, false, false, true )]
        public void IsGroupReachable_InactiveArchivedOrNotPublicGroup( bool isActive, bool isArchived, bool isPublic, bool hasActiveListing, bool groupTypeAllowed )
        {
            Assert.False( ContactTargetRules.IsGroupReachable( isActive, isArchived, isPublic, hasActiveListing, groupTypeAllowed ) );
        }

        [Fact]
        public void IsListingReachable_ApprovedCurrentListingOfActivePublicGroup()
        {
            Assert.True( ContactTargetRules.IsListingReachable( approved: true, inDates: true, hasGroup: true, groupIsActive: true, groupIsArchived: false, groupIsPublic: true ) );
        }

        // Each flag fails the rule on its own.
        [Theory]
        [InlineData( false, true, true, true, false, true )]
        [InlineData( true, false, true, true, false, true )]
        [InlineData( true, true, false, true, false, true )]
        [InlineData( true, true, true, false, false, true )]
        [InlineData( true, true, true, true, true, true )]
        [InlineData( true, true, true, true, false, false )]
        public void IsListingReachable_OneConditionNotMet( bool approved, bool inDates, bool hasGroup, bool groupIsActive, bool groupIsArchived, bool groupIsPublic )
        {
            Assert.False( ContactTargetRules.IsListingReachable( approved, inDates, hasGroup, groupIsActive, groupIsArchived, groupIsPublic ) );
        }

        [Fact]
        public void IsListingReachable_NoGroup()
        {
            Assert.False( ContactTargetRules.IsListingReachable( approved: true, inDates: true, hasGroup: false, groupIsActive: false, groupIsArchived: false, groupIsPublic: false ) );
        }
    }
}
