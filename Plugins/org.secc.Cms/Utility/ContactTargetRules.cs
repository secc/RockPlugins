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
namespace org.secc.Cms.Utility
{
    /// <summary>
    /// Decides whether the group or publish group named in a Contact Group Leaders request may be contacted.
    /// </summary>
    public static class ContactTargetRules
    {
        /// <summary>
        /// A group may be contacted when it is active, not archived and public, and it either has an active
        /// publish group or its group type is one the block allows without a listing.
        /// </summary>
        /// <param name="isActive">The group is active.</param>
        /// <param name="isArchived">The group is archived.</param>
        /// <param name="isPublic">The group is public.</param>
        /// <param name="hasActiveListing">The group has an Approved publish group whose dates include today.</param>
        /// <param name="groupTypeAllowed">The group's type is in the block's "Group Types Allowed Without A Listing" setting.</param>
        /// <returns>True when the group's leaders may be contacted.</returns>
        public static bool IsGroupReachable( bool isActive, bool isArchived, bool isPublic, bool hasActiveListing, bool groupTypeAllowed )
        {
            return isActive && !isArchived && isPublic && ( hasActiveListing || groupTypeAllowed );
        }

        /// <summary>
        /// A publish group may be contacted when it is Approved, its dates include today, and its group exists
        /// and is active, not archived and public.
        /// </summary>
        /// <param name="approved">The publish group's status is Approved.</param>
        /// <param name="inDates">The publish group's start and end dates include today.</param>
        /// <param name="hasGroup">The publish group has a group.</param>
        /// <param name="groupIsActive">The group is active.</param>
        /// <param name="groupIsArchived">The group is archived.</param>
        /// <param name="groupIsPublic">The group is public.</param>
        /// <returns>True when the publish group's contact may be contacted.</returns>
        public static bool IsListingReachable( bool approved, bool inDates, bool hasGroup, bool groupIsActive, bool groupIsArchived, bool groupIsPublic )
        {
            return approved && inDates && hasGroup && groupIsActive && !groupIsArchived && groupIsPublic;
        }
    }
}
