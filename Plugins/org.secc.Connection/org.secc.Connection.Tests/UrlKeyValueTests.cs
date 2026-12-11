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
using System.Reflection;
using System.Web.UI;
using System.Web.UI.HtmlControls;
using System.Web.UI.WebControls;
using Rock;
using Rock.Data;
using Rock.Model;
using Rock.Web.Cache;
using Rock.Web.UI.Controls;
using Xunit;

namespace org.secc.Connection
{
    /// <summary>
    /// Test build only: sets the "Group Member Attribute Keys - URL" setting and runs the block's
    /// group member attribute step.
    /// </summary>
    public partial class VolunteerSignupFormConnections
    {
        internal void UseUrlKeysForTest( params string[] keys )
        {
            _urlKeys = keys.ToList();
        }

        internal void AddGroupMemberAttributesForTest( RockContext rockContext )
        {
            AddGroupMemberAttributes( rockContext );
        }

        internal Dictionary<string, AttributeValueCache> GetGroupMemberAttributesForTest( RockContext rockContext, int roleRequestIndex )
        {
            return GetGroupMemberAttributes( rockContext, roleRequestIndex );
        }
    }
}

namespace org.secc.Connection.Tests
{
    /// <summary>
    /// Which group member attribute values the Volunteer Signup Form - Connections block takes from the
    /// link ("Group Member Attribute Keys - URL"), for each way a link names the group (URL GroupId, or a
    /// RoleRequests JSON list): what the form displays for the attribute, and the value it keeps for the
    /// connection request.
    /// </summary>
    public class UrlKeyValueTests
    {
        private const int GroupId = 10;
        private const int OtherGroupId = 11;
        private const int RoleId = 100;

        private const string UrlKey = "Shift";
        private const string LavaKey = "Location";
        private const string TextKey = "Team";

        private const string LinkValue = "Value from link";
        private const string DefaultValue = "Default value";

        /// <summary>
        /// The field types that take a value from the link.
        /// </summary>
        public static readonly string[] UrlValueFieldTypes =
        {
            Rock.SystemGuid.FieldType.DEFINED_VALUE,
            Rock.SystemGuid.FieldType.CAMPUS,
            Rock.SystemGuid.FieldType.CAMPUSES,
            Rock.SystemGuid.FieldType.SINGLE_SELECT,
            Rock.SystemGuid.FieldType.MULTI_SELECT,
            Rock.SystemGuid.FieldType.TEXT,
            Rock.SystemGuid.FieldType.SCHEDULE,
            Rock.SystemGuid.FieldType.SCHEDULES,
            Rock.SystemGuid.FieldType.LOCATION
        };

        /// <summary>
        /// Field types that do not take a value from the link.
        /// </summary>
        public static readonly string[] OtherFieldTypes =
        {
            Rock.SystemGuid.FieldType.LAVA,
            Rock.SystemGuid.FieldType.MEMO,
            Rock.SystemGuid.FieldType.HTML,
            Rock.SystemGuid.FieldType.PHONE_NUMBER,
            Rock.SystemGuid.FieldType.EMAIL,
            Rock.SystemGuid.FieldType.URL_LINK,
            Rock.SystemGuid.FieldType.CODE_EDITOR
        };

        public static IEnumerable<object[]> UrlValueFieldTypeData => UrlValueFieldTypes.Select( g => new object[] { g } );

        public static IEnumerable<object[]> OtherFieldTypeData => OtherFieldTypes.Select( g => new object[] { g } );

        /// <summary>
        /// Field type cache entries by field type guid. The Lava field type is the real one; every other
        /// field type here displays its value the way the Text field type does, so displaying a value needs
        /// no database. Only the field type's guid decides whether the link's value applies.
        /// </summary>
        private static readonly Dictionary<string, FieldTypeCache> FieldTypes = new Dictionary<string, FieldTypeCache>( StringComparer.OrdinalIgnoreCase );

        static UrlKeyValueTests()
        {
            // The block reads the phone types when it is created. Rock's cache is in memory, so these entries
            // stand in for the database.
            DefinedValueCache.Get( Cacheable( new DefinedValue { Id = 12, Guid = Rock.SystemGuid.DefinedValue.PERSON_PHONE_TYPE_MOBILE.AsGuid(), Value = "Mobile" } ) );
            DefinedValueCache.Get( Cacheable( new DefinedValue { Id = 13, Guid = Rock.SystemGuid.DefinedValue.PERSON_PHONE_TYPE_HOME.AsGuid(), Value = "Home" } ) );

            var fieldTypeId = 900;
            foreach ( var guid in UrlValueFieldTypes.Concat( OtherFieldTypes ) )
            {
                var fieldTypeClass = guid == Rock.SystemGuid.FieldType.LAVA ? typeof( Rock.Field.Types.LavaFieldType ) : typeof( Rock.Field.Types.TextFieldType );
                FieldTypes.Add( guid, FieldTypeCache.Get( Cacheable( new FieldType
                {
                    Id = fieldTypeId++,
                    Guid = guid.AsGuid(),
                    Name = "Field type " + guid,
                    Assembly = "Rock",
                    Class = fieldTypeClass.FullName
                } ) ) );
            }
        }

        /// <summary>
        /// Gives an entity what Rock's cache would otherwise read from the database when caching it: its
        /// entity type Id and its (empty) attributes.
        /// </summary>
        private static T Cacheable<T>( T entity ) where T : Rock.Data.Entity<T>, new()
        {
            typeof( Rock.Data.Entity<T> )
                .GetField( "_typeId", BindingFlags.Instance | BindingFlags.NonPublic )
                .SetValue( entity, ( int? ) 1000 );
            var hasAttributes = ( Rock.Attribute.IHasAttributes ) entity;
            hasAttributes.Attributes = new Dictionary<string, AttributeCache>();
            hasAttributes.AttributeValues = new Dictionary<string, AttributeValueCache>();
            return entity;
        }

        /// <summary>
        /// An active group member attribute with a default value, in Rock's attribute cache (the display
        /// step reads it back by Id).
        /// </summary>
        private static AttributeCache MemberAttribute( int id, string key, string fieldTypeGuid )
        {
            var attribute = Cacheable( new Rock.Model.Attribute
            {
                Id = id,
                Guid = Guid.NewGuid(),
                Key = key,
                Name = key + " attribute",
                FieldTypeId = FieldTypes[fieldTypeGuid].Id,
                DefaultValue = DefaultValue,
                IsActive = true
            } );
            return AttributeCache.Get( attribute );
        }

        private class TestBlock : VolunteerSignupFormConnections
        {
            /// <summary>
            /// The member attributes of each group, by group Id.
            /// </summary>
            public Dictionary<int, List<AttributeCache>> GroupAttributes { get; } = new Dictionary<int, List<AttributeCache>>();

            public TestBlock( params string[] urlKeys )
            {
                CreateControls();
                tbLastName = new RockTextBox();
                UseUrlKeysForTest( urlKeys );
            }

            protected override GroupMember NewAttributeMember( RockContext rockContext, int groupId )
            {
                List<AttributeCache> attributes;
                if ( !GroupAttributes.TryGetValue( groupId, out attributes ) )
                {
                    return null;
                }

                var groupMember = new GroupMember { GroupId = groupId };
                groupMember.Attributes = attributes.ToDictionary( a => a.Key, a => a );
                groupMember.AttributeValues = attributes.ToDictionary( a => a.Key, a => new AttributeValueCache { AttributeId = a.Id, Value = a.DefaultValue } );
                return groupMember;
            }

            /// <summary>
            /// Binds the role repeater with one item per role request, holding the controls the .ascx
            /// declares in its item template, then runs the group member attribute step.
            /// </summary>
            public void Run( int roleRequestCount )
            {
                rptGroupRoleAttributes = new Repeater { ItemTemplate = new RoleItemTemplate() };
                rptGroupRoleAttributes.DataSource = Enumerable.Range( 0, roleRequestCount ).ToList();
                rptGroupRoleAttributes.DataBind();

                // Never connects: the only database read on this path (the group and its member attributes)
                // is replaced above.
                AddGroupMemberAttributesForTest( UnusedContext() );
            }

            /// <summary>
            /// The group member attribute values the block saves with the connection request for the role
            /// request at the given index, or null when it saves none.
            /// </summary>
            public Dictionary<string, AttributeValueCache> ValuesOnConnect( int index )
            {
                return GetGroupMemberAttributesForTest( UnusedContext(), index );
            }

            /// <summary>
            /// Sets the form's group value for the role request at the given index, as a form post would.
            /// </summary>
            public void PostedGroupId( int index, string value )
            {
                ( ( HiddenField ) rptGroupRoleAttributes.Items[index].FindControl( "hdnGroupId" ) ).Value = value;
            }

            private static RockContext UnusedContext()
            {
                return new RockContext( "name=UnusedByTheseTests" );
            }

            /// <summary>
            /// The values kept for each role request's connection request.
            /// </summary>
            public List<Dictionary<string, string>> KeptValues
            {
                get { return ( List<Dictionary<string, string>> ) ViewState["SelectedAttributes"]; }
                set { ViewState["SelectedAttributes"] = value; }
            }

            /// <summary>
            /// The displayed value (the dd element's HTML) for each attribute name shown for a role request.
            /// </summary>
            public Dictionary<string, string> Displayed( int index )
            {
                var displayed = new Dictionary<string, string>();
                var phAttributes = rptGroupRoleAttributes.Items[index].FindControl( "phAttributes" );
                foreach ( var dl in Descendants( phAttributes ).OfType<HtmlGenericControl>().Where( c => c.TagName == "dl" ) )
                {
                    var pairs = dl.Controls.OfType<HtmlGenericControl>().ToList();
                    for ( var i = 0; i + 1 < pairs.Count; i += 2 )
                    {
                        displayed[pairs[i].InnerText] = pairs[i + 1].InnerHtml;
                    }
                }

                return displayed;
            }

            private static IEnumerable<Control> Descendants( Control control )
            {
                foreach ( Control child in control.Controls )
                {
                    yield return child;
                    foreach ( var descendant in Descendants( child ) )
                    {
                        yield return descendant;
                    }
                }
            }
        }

        private class RoleItemTemplate : ITemplate
        {
            public void InstantiateIn( Control container )
            {
                container.Controls.Add( new RockLiteral { ID = "ltRole" } );
                container.Controls.Add( new HiddenField { ID = "hdnGroupId" } );
                container.Controls.Add( new PlaceHolder { ID = "phAttributes" } );
            }
        }

        private static int _nextAttributeId = 5000;

        /// <summary>
        /// A block whose URL keys are the given keys, with one group whose member attributes are the given
        /// attributes, and a link naming that group by URL GroupId.
        /// </summary>
        private static TestBlock UrlLinkBlock( string[] urlKeys, params AttributeCache[] attributes )
        {
            var block = new TestBlock( urlKeys );
            block.GroupAttributes[GroupId] = attributes.ToList();
            block.TestPageParameters["GroupId"] = GroupId.ToString();
            block.TestPageParameters["GroupTypeRoleId"] = RoleId.ToString();
            return block;
        }

        [Theory]
        [MemberData( nameof( UrlValueFieldTypeData ) )]
        public void UrlGroupId_UrlValueFieldType_ValueFromLinkIsShownAndKept( string fieldTypeGuid )
        {
            var attribute = MemberAttribute( _nextAttributeId++, UrlKey, fieldTypeGuid );
            var block = UrlLinkBlock( new[] { UrlKey }, attribute );
            block.TestPageParameters[UrlKey] = LinkValue;

            block.Run( 1 );

            Assert.Equal( LinkValue, block.KeptValues.Single()[UrlKey] );
            Assert.Equal( LinkValue, block.Displayed( 0 )[attribute.Name] );
        }

        [Theory]
        [MemberData( nameof( OtherFieldTypeData ) )]
        public void UrlGroupId_OtherFieldType_ValueFromLinkIsIgnored( string fieldTypeGuid )
        {
            var attribute = MemberAttribute( _nextAttributeId++, UrlKey, fieldTypeGuid );
            var block = UrlLinkBlock( new[] { UrlKey }, attribute );
            block.TestPageParameters[UrlKey] = LinkValue;

            block.Run( 1 );

            Assert.Empty( block.KeptValues.Single() );
            Assert.Equal( DefaultValue, block.Displayed( 0 )[attribute.Name] );
        }

        [Fact]
        public void UrlGroupId_NoSuchGroup_NothingIsShownOrKept()
        {
            var attribute = MemberAttribute( _nextAttributeId++, UrlKey, Rock.SystemGuid.FieldType.TEXT );
            var block = UrlLinkBlock( new[] { UrlKey }, attribute );
            block.TestPageParameters["GroupId"] = "99";
            block.TestPageParameters[UrlKey] = LinkValue;

            block.Run( 1 );

            Assert.Empty( block.KeptValues.Single() );
            Assert.Empty( block.Displayed( 0 ) );
        }

        /// <summary>
        /// A RoleRequests JSON list in which one request names no group, at each position, followed in order
        /// by a group whose attribute for the URL key is Lava and one whose attribute for that key is Text.
        /// </summary>
        public static IEnumerable<object[]> NoGroupPositionData => new[] { 0, 1, 2 }.Select( p => new object[] { p } );

        [Theory]
        [MemberData( nameof( NoGroupPositionData ) )]
        public void RoleRequestsJson_RequestWithNoGroup_OtherRequestsKeepTheirOwnValues( int noGroupPosition )
        {
            var lava = MemberAttribute( _nextAttributeId++, UrlKey, Rock.SystemGuid.FieldType.LAVA );
            var text = MemberAttribute( _nextAttributeId++, UrlKey, Rock.SystemGuid.FieldType.TEXT );
            var block = new TestBlock( UrlKey );
            block.GroupAttributes[GroupId] = new List<AttributeCache> { lava };
            block.GroupAttributes[OtherGroupId] = new List<AttributeCache> { text };

            var groupIds = new List<int> { GroupId, OtherGroupId };
            groupIds.Insert( noGroupPosition, 0 );
            var lavaIndex = groupIds.IndexOf( GroupId );
            var textIndex = groupIds.IndexOf( OtherGroupId );

            // The value comes from a plain URL parameter, which the block merges into each request.
            block.TestPageParameters["RoleRequests"] = groupIds
                .Select( id => new VolunteerSignupFormConnections.ConnectionRoleRequest { GroupId = id, GroupTypeRoleId = RoleId } )
                .ToList()
                .ToJson();
            block.TestPageParameters[UrlKey] = LinkValue;

            block.Run( 3 );

            Assert.Equal( 3, block.KeptValues.Count );
            Assert.Empty( block.KeptValues[noGroupPosition] );
            Assert.Empty( block.KeptValues[lavaIndex] );
            Assert.Equal( LinkValue, block.KeptValues[textIndex][UrlKey] );

            Assert.Null( block.ValuesOnConnect( noGroupPosition ) );
            Assert.Equal( DefaultValue, block.ValuesOnConnect( lavaIndex )[UrlKey].Value );
            Assert.Equal( LinkValue, block.ValuesOnConnect( textIndex )[UrlKey].Value );
        }

        [Fact]
        public void OnConnect_KeptValues_ApplyOnlyToUrlValueFieldTypes()
        {
            var lava = MemberAttribute( _nextAttributeId++, LavaKey, Rock.SystemGuid.FieldType.LAVA );
            var text = MemberAttribute( _nextAttributeId++, TextKey, Rock.SystemGuid.FieldType.TEXT );
            var block = UrlLinkBlock( new[] { LavaKey, TextKey }, lava, text );
            block.Run( 1 );

            // Kept values for both keys; on connect each value is checked against the member's own attribute.
            block.KeptValues = new List<Dictionary<string, string>>
            {
                new Dictionary<string, string> { { LavaKey, "Kept lava value" }, { TextKey, "Kept text value" } }
            };

            var values = block.ValuesOnConnect( 0 );

            Assert.Equal( DefaultValue, values[LavaKey].Value );
            Assert.Equal( "Kept text value", values[TextKey].Value );
        }

        /// <summary>
        /// The form posts a group value for the request: another group, an empty value or a value that is not
        /// a number.
        /// </summary>
        public static IEnumerable<object[]> OtherPostedGroupData => new[] { OtherGroupId.ToString(), string.Empty, "not a number" }.Select( v => new object[] { v } );

        [Theory]
        [MemberData( nameof( OtherPostedGroupData ) )]
        public void OnConnect_FormGroupIsNotTheRequestGroup_NoValuesAreReturned( string postedGroupId )
        {
            var text = MemberAttribute( _nextAttributeId++, UrlKey, Rock.SystemGuid.FieldType.TEXT );
            var lava = MemberAttribute( _nextAttributeId++, UrlKey, Rock.SystemGuid.FieldType.LAVA );
            var block = UrlLinkBlock( new[] { UrlKey }, text );
            block.GroupAttributes[OtherGroupId] = new List<AttributeCache> { lava };
            block.TestPageParameters[UrlKey] = LinkValue;
            block.Run( 1 );

            // The form's group is the link's group: the kept value is returned.
            Assert.Equal( LinkValue, block.ValuesOnConnect( 0 )[UrlKey].Value );

            block.PostedGroupId( 0, postedGroupId );

            Assert.Null( block.ValuesOnConnect( 0 ) );
        }

        [Fact]
        public void UrlGroupId_LavaAndTextAttributes_OnlyTheTextValueIsTaken()
        {
            var lava = MemberAttribute( _nextAttributeId++, LavaKey, Rock.SystemGuid.FieldType.LAVA );
            var text = MemberAttribute( _nextAttributeId++, TextKey, Rock.SystemGuid.FieldType.TEXT );
            var block = UrlLinkBlock( new[] { LavaKey, TextKey }, lava, text );
            block.TestPageParameters[LavaKey] = "Lava link value";
            block.TestPageParameters[TextKey] = "Text link value";

            block.Run( 1 );

            var kept = block.KeptValues.Single();
            Assert.Equal( new[] { TextKey }, kept.Keys.ToArray() );
            Assert.Equal( "Text link value", kept[TextKey] );
            var displayed = block.Displayed( 0 );
            Assert.Equal( DefaultValue, displayed[lava.Name] );
            Assert.Equal( "Text link value", displayed[text.Name] );
        }

        [Fact]
        public void RoleRequestsJson_LavaAndTextAttributes_OnlyTheTextValuesAreTaken()
        {
            var lava = MemberAttribute( _nextAttributeId++, LavaKey, Rock.SystemGuid.FieldType.LAVA );
            var text = MemberAttribute( _nextAttributeId++, TextKey, Rock.SystemGuid.FieldType.TEXT );
            var block = new TestBlock( LavaKey, TextKey );
            block.GroupAttributes[GroupId] = new List<AttributeCache> { lava, text };
            block.GroupAttributes[OtherGroupId] = new List<AttributeCache> { lava, text };

            // The first request carries both values in its JSON; the second gets them from plain URL
            // parameters, which the block merges into each request.
            block.TestPageParameters["RoleRequests"] = new List<VolunteerSignupFormConnections.ConnectionRoleRequest>
            {
                new VolunteerSignupFormConnections.ConnectionRoleRequest
                {
                    GroupId = GroupId,
                    GroupTypeRoleId = RoleId,
                    Attributes = new Dictionary<string, string> { { LavaKey, "Lava JSON value" }, { TextKey, "Text JSON value" } }
                },
                new VolunteerSignupFormConnections.ConnectionRoleRequest
                {
                    GroupId = OtherGroupId,
                    GroupTypeRoleId = RoleId
                }
            }.ToJson();
            block.TestPageParameters[LavaKey] = "Lava link value";
            block.TestPageParameters[TextKey] = "Text link value";

            block.Run( 2 );

            Assert.Equal( 2, block.KeptValues.Count );
            Assert.Equal( new[] { TextKey }, block.KeptValues[0].Keys.ToArray() );
            Assert.Equal( "Text JSON value", block.KeptValues[0][TextKey] );
            Assert.Equal( new[] { TextKey }, block.KeptValues[1].Keys.ToArray() );
            Assert.Equal( "Text link value", block.KeptValues[1][TextKey] );

            Assert.Equal( DefaultValue, block.Displayed( 0 )[lava.Name] );
            Assert.Equal( "Text JSON value", block.Displayed( 0 )[text.Name] );
            Assert.Equal( DefaultValue, block.Displayed( 1 )[lava.Name] );
            Assert.Equal( "Text link value", block.Displayed( 1 )[text.Name] );
        }
    }
}
