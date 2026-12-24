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
// <copyright>
// Copyright by the Spark Development Network
//
// Licensed under the Rock Community License (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
// http://www.rockrms.com/license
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
using System.ComponentModel;
using System.Linq;
using System.Web.UI;
using System.Web.UI.WebControls;
using Rock;
using Rock.Attribute;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.Web.Cache;
using Rock.Web.UI;
using Rock.Web.UI.Controls;

namespace org.secc.Connection
{
    /// <summary>
    /// 
    /// </summary>
    [DisplayName( "Volunteer Signup Form - Connections" )]
    [Category( "SECC > Connection" )]
    [Description( "Block used to sign up for a connection opportunity." )]

    [BooleanField( "Display Phone", "Whether to display phone", true, "", 0 )]
    [BooleanField( "Display Birthdate", "Whether to display birthdate", true, "", 1 )]
    [BooleanField( "Display Comments", "Whether to display the comments box", true, "", 2 )]
    [TextField( "Connect Button Text", "The wording that should be used for the connect button", true, "Connect", "", 3 )]
    [CodeEditorField( "Lava Template",
        Description = "Lava template to use to display the response message.",
        EditorMode = CodeEditorMode.Lava,
        EditorHeight = 400,
        IsRequired = true,
        DefaultValue = @"{% include '~~/Assets/Lava/OpportunityResponseMessage.lava' %}",
        Order = 4 )]
    [BooleanField( "Enable Debug", "Display a list of merge fields available for lava.", false, "", 5 )]
    [BooleanField( "Enable Campus Context", "If the page has a campus context it's value will be used as a filter", true, "", 6 )]
    [DefinedValueField( "2E6540EA-63F0-40FE-BE50-F2A84735E600", "Connection Status", "The connection status to use for new individuals (default: 'Web Prospect'.)", true, false, "368DD475-242C-49C4-A42C-7278BE690CC2", "", 7 )]
    [DefinedValueField( "8522BADD-2871-45A5-81DD-C76DA07E2E7E", "Record Status", "The record status to use for new individuals (default: 'Pending'.)", true, false, "283999EC-7346-42E3-B807-BCE9B2BABB49", "", 8 )]
    [TextField( "Group Member Attribute Keys - URL", "The key of any group member attributes that you would like to be set via the URL.  Enter as comma separated values.", false, key: "UrlKeys", order: 9 )]
    [TextField( "Group Member Attribute Keys - Form", "The key of the group member attributes to show an edit control for on the opportunity signup.  Enter as comma separated values.", false, key: "FormKeys", order: 10 )]
    [BooleanField( "Display Add Another", "Whether to display the \"Connect and Add Another\" button", false, "", 11 )]
    [TextField( "Comment label text", "The wording that should be used for the comment box title", true, "Comments", "", 12 )]
    [BooleanField( "Comments Required", "Whether the comment are required", true, "", 13 )]
    [CodeEditorField( "Waiver Text",
        Description = "Optional waiver/legal text (supports Lava) shown directly above the Connect button. Leave blank to display nothing.",
        EditorMode = CodeEditorMode.Lava,
        EditorHeight = 200,
        IsRequired = false,
        Order = 14 )]
    [TextField( "Signup-Blocking Requirement Types", "Comma-separated Group Requirement Type names that should hard-block a signup at the form when not met (e.g. 'Over 18 Years Old, Over 14 Years Old'). Leave blank to block none - requirements still evaluate/pass through onto the connection request as before.", false, key: "SignupBlockingRequirementTypes", order: 15 )]

    public partial class VolunteerSignupFormConnections : RockBlock
    {
        #region Fields

        DefinedValueCache _homePhone = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.PERSON_PHONE_TYPE_HOME );
        DefinedValueCache _cellPhone = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.PERSON_PHONE_TYPE_MOBILE );

        private List<string> _urlKeys = null;
        /// <summary>
        /// The configured "Group Member Attribute Keys - URL" keys. De-duplicated case-insensitively:
        /// GetAttributeValues does not de-dupe, so a "Key,Key" entry would otherwise be applied twice
        /// and throw on the ViewState dictionary Add in AddGroupMemberAttributes.
        /// </summary>
        private List<string> UrlKeys
        {
            get
            {
                if ( _urlKeys == null )
                {
                    _urlKeys = GetAttributeValues( "UrlKeys" ).Distinct( StringComparer.OrdinalIgnoreCase ).ToList();
                }
                return _urlKeys;
            }
        }

        private List<ConnectionRoleRequest> _roleRequests = null;
        List<ConnectionRoleRequest> RoleRequests
        {
            get
            {

                if ( _roleRequests == null )
                {
                    _roleRequests = PageParameter( "RoleRequests" ).FromJsonOrNull<List<ConnectionRoleRequest>>();
                    if ( _roleRequests == null )
                    {
                        _roleRequests = new List<ConnectionRoleRequest>();
                        var roleRequest = new ConnectionRoleRequest();
                        roleRequest.GroupId = PageParameter( "GroupId" ).AsInteger();
                        roleRequest.GroupTypeRoleId = PageParameter( "GroupTypeRoleId" ).AsInteger();
                        if ( roleRequest.GroupTypeRoleId == 0 && PageParameter( "GroupTypeRole" ).AsGuidOrNull().HasValue )
                        {
                            roleRequest.GroupTypeRoleId = LoadGroupTypeRole( PageParameter( "GroupTypeRole" ).AsGuid() ).Id;
                        }
                        _roleRequests.Add( roleRequest );
                    }
                    foreach ( var roleRequest in _roleRequests )
                    {
                        // The CardWizard template passes a RoleRequests JSON whose Attributes dictionary
                        // only contains the final partition's value; earlier partitions (e.g. a leading
                        // DefinedType) arrive as plain URL parameters. Merge URL keys into the dictionary
                        // rather than only parsing them when it is null, or those earlier partition values
                        // never reach the connection request. A non-empty JSON value keeps priority.
                        //
                        // Rebuilt case-insensitively to match PageParameter, which resolves route and
                        // query keys case-insensitively; in an ordinal dictionary a casing difference
                        // between the JSON key and the configured setting adds a second entry and hands
                        // the URL value priority over the volunteer's actual selection. Copied by hand
                        // rather than through the case-insensitive copy constructor, which throws when
                        // the caller-supplied JSON holds two keys differing only in case.
                        var attributes = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
                        if ( roleRequest.Attributes != null )
                        {
                            foreach ( var attribute in roleRequest.Attributes )
                            {
                                attributes[attribute.Key] = attribute.Value;
                            }
                        }
                        roleRequest.Attributes = attributes;

                        foreach ( string urlKey in UrlKeys )
                        {
                            string jsonValue;
                            attributes.TryGetValue( urlKey, out jsonValue );

                            // A present-but-blank JSON value is not a selection - AddGroupMemberAttributes
                            // discards it - so treat it as absent and let the URL supply the value.
                            if ( !string.IsNullOrWhiteSpace( jsonValue ) )
                            {
                                continue;
                            }

                            var urlValue = PageParameter( urlKey );
                            if ( !string.IsNullOrWhiteSpace( urlValue ) )
                            {
                                attributes[urlKey] = urlValue;
                            }
                        }
                    }

                }

                // Handle any situation where we have a 0 role id
                if ( _roleRequests.Any( rr => rr.GroupId > 0 && rr.GroupTypeRoleId == 0 ) )
                {
                    foreach ( var roleRequest in _roleRequests )
                    {

                        if ( roleRequest.GroupId > 0 && roleRequest.GroupTypeRole.AsGuidOrNull().HasValue )
                        {
                            roleRequest.GroupTypeRoleId = LoadGroupTypeRole( roleRequest.GroupTypeRole.AsGuid() ).Id;
                        }

                        // Get the Default role from this group
                        if ( roleRequest.GroupId > 0 && roleRequest.GroupTypeRoleId == 0 )
                        {
                            Group group = new GroupService( new RockContext() ).Get( roleRequest.GroupId );
                            if ( group != null && group.GroupType.DefaultGroupRoleId.HasValue )
                            {
                                roleRequest.GroupTypeRoleId = group.GroupType.DefaultGroupRoleId.Value;
                            }
                        }
                    }
                }


                return _roleRequests;
            }
        }
        #endregion

        #region Control Methods

        /// <summary>
        /// Raises the <see cref="E:System.Web.UI.Control.Init" /> event.
        /// </summary>
        /// <param name="e">An <see cref="T:System.EventArgs" /> object that contains the event data.</param>
        protected override void OnInit( EventArgs e )
        {
            base.OnInit( e );
            // this event gets fired after block settings are updated. it's nice to repaint the screen if these settings would alter it
            this.BlockUpdated += Block_BlockUpdated;
            this.AddConfigurationUpdateTrigger( upnlOpportunityDetail );
        }

        /// <summary>
        /// Raises the <see cref="E:System.Web.UI.Control.Load" /> event.
        /// </summary>
        /// <param name="e">The <see cref="T:System.EventArgs" /> object that contains the event data.</param>
        protected override void OnLoad( EventArgs e )
        {
            base.OnLoad( e );

            nbErrorMessage.Visible = false;

            btnConnectandAddAnother.Visible = GetAttributeValue( "DisplayAddAnother" ).AsBoolean();

            if ( !Page.IsPostBack )
            {
                ShowDetail( PageParameter( "OpportunityId" ).AsInteger() );
            }
        }

        private void BindPhoneTypeDropdown()
        {
            ddlPhoneType.Items.Clear();

            ddlPhoneType.Items.Add( new ListItem( "Mobile", _cellPhone.Guid.ToString() ) );
            ddlPhoneType.Items.Add( new ListItem( "Home", _homePhone.Guid.ToString() ) );

            // Set default to mobile
            ddlPhoneType.SelectedValue = _cellPhone.Guid.ToString();
        }


        /// <summary>
        /// Handles the BlockUpdated event of the control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void Block_BlockUpdated( object sender, EventArgs e )
        {
            ShowDetail( PageParameter( "OpportunityId" ).AsInteger() );
        }

        #endregion

        #region Events

        /// <summary>
        /// ROCK-8790: On a blocked signup, revert a birthday that was filled from the form THIS
        /// request (new person, or a matched person who had none on file) back to null, so a
        /// corrected resubmit re-reads the form value. An existing on-file birthday is never
        /// touched (the caller only invokes this when it filled the value this request).
        /// Uses a SEPARATE RockContext so it commits only the birthday revert — never the
        /// ConnectionRequests added earlier in the submit loop on the main context (which is
        /// abandoned without SaveChanges to keep a blocked submit all-or-nothing).
        /// </summary>
        /// <param name="personId">The person identifier whose form-filled birthday to clear.</param>
        private void RevertFormBirthDate( int personId )
        {
            using ( var revertContext = new RockContext() )
            {
                var revertPerson = new PersonService( revertContext ).Get( personId );
                if ( revertPerson != null )
                {
                    revertPerson.SetBirthDate( null );
                    revertContext.SaveChanges();
                }
            }
        }

        /// <summary>
        /// Handles the Click event of the btnEdit control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void btnConnect_Click( object sender, EventArgs e )
        {
            // ROCK-8790: Clear any prior eligibility-block message up front. It persists via
            // ViewState and pnlSignup stays visible on "Connect and Add Another", so a stale
            // message would otherwise linger. Done here (not in the gate) because the gate is
            // skipped entirely when the setting is blank.
            lRequirementBlockMessage.Text = string.Empty;
            lRequirementBlockMessage.Visible = false;

            using ( var rockContext = CreateRockContext() )
            {
                var connectionRequestService = new ConnectionRequestService( rockContext );
                var personService = new PersonService( rockContext );

                // Get the opportunity and default status
                int opportunityId = PageParameter( "OpportunityId" ).AsInteger();
                var opportunity = LoadOpportunity( rockContext, opportunityId );

                if ( !IsOpenForSignup( opportunity ) )
                {
                    pnlSignup.Visible = false;
                    ShowError( "Incorrect Opportunity Type", opportunity == null ? "The requested opportunity does not exist." : "This opportunity isn't taking signups right now." );
                    return;
                }

                int defaultStatusId = opportunity.ConnectionType.ConnectionStatuses
                    .Where( s => s.IsDefault )
                    .Select( s => s.Id )
                    .FirstOrDefault();

                // If opportunity is valid and has a default status
                if ( defaultStatusId > 0 )
                {
                    Person person = null;

                    // ROCK-8790: Tracks whether we set BirthDate from the form THIS request (new person,
                    // or matched person who had none on file). Only such a value is reverted on a blocked
                    // submit — an existing on-file birthday is never touched.
                    bool birthDateFilledFromForm = false;

                    // Set when the registrant was entered with someone else's email (a parent signing up a
                    // child), so the parent's phone and email are not copied onto the child.
                    bool enteredForHouseholdMember = false;
                    int? householdFamilyId = null;
                    bool contactOwnerFound = false;

                    string firstName = tbFirstName.Text.Trim();
                    string lastName = tbLastName.Text.Trim();
                    // A hidden picker still holds the value ShowDetail prefilled from the current person.
                    DateTime? birthdate = bpBirthdate.Visible ? bpBirthdate.SelectedDate : null;
                    string email = tbEmail.Text.Trim();
                    int? campusId = cpCampus.SelectedCampusId;

                    // if a person guid was passed in from the query string use that
                    if ( RockPage.PageParameter( "PersonGuid" ) != null && !string.IsNullOrWhiteSpace( RockPage.PageParameter( "PersonGuid" ) ) )
                    {
                        Guid? personGuid = RockPage.PageParameter( "PersonGuid" ).AsGuidOrNull();

                        if ( personGuid.HasValue )
                        {
                            person = personService.Get( personGuid.Value );
                        }
                    }
                    else if ( CurrentPerson != null &&
                      CurrentPerson.LastName.Equals( lastName, StringComparison.OrdinalIgnoreCase ) &&
                      ( CurrentPerson.NickName.Equals( firstName, StringComparison.OrdinalIgnoreCase ) || CurrentPerson.FirstName.Equals( firstName, StringComparison.OrdinalIgnoreCase ) ) &&
                      string.Equals( CurrentPerson.Email, email, StringComparison.OrdinalIgnoreCase ) )
                    {
                        // If the name and email entered are the same as current person (wasn't changed), use the current person
                        person = personService.Get( CurrentPerson.Id );
                    }

                    else
                    {
                        var personMatches = personService.FindPersons( firstName, lastName, email ).ToList();
                        if ( bpBirthdate.Visible )
                        {
                            personMatches = personMatches.Where( p => p.BirthDate == birthdate ).ToList();
                        }

                        if ( personMatches.Count() == 1 &&
                            personMatches.First().Email != null &&
                            email.ToLower().Trim() == personMatches.First().Email.ToLower().Trim() )
                        {
                            // If one person with same name and email address exists, use that person
                            person = personMatches.First();
                        }
                        else
                        {
                            // A parent signing up a child usually enters their own email, so the match above
                            // fails for the child. Look for the child in the parent's family before creating
                            // anyone, or a duplicate is created in a family of its own carrying the parent's
                            // phone and family check-in shows it as a second family.
                            person = FindHouseholdMember( rockContext, firstName, lastName, birthdate, email, out householdFamilyId, out contactOwnerFound );

                            // No email or phone typed into the form is written onto someone reached through
                            // their family, whatever email they have on file. A birthdate is still filled in
                            // when they have none (ROCK-8790, below) so the requirement gate can evaluate it.
                            enteredForHouseholdMember = person != null;
                        }
                    }

                    // If person was not found, create a new one
                    if ( person == null )
                    {
                        // If a match was not found, create a new person
                        var dvcConnectionStatus = DefinedValueCache.Get( GetAttributeValue( "ConnectionStatus" ).AsGuid() );
                        var dvcRecordStatus = DefinedValueCache.Get( GetAttributeValue( "RecordStatus" ).AsGuid() );

                        // A minor entered with a parent's contact info belongs in the parent's family
                        bool isMinor = birthdate.HasValue && birthdate.Value > RockDateTime.Today.AddYears( -18 );
                        bool addToHousehold = householdFamilyId.HasValue && isMinor;

                        // Even without a single family to join (email on adults in two families, a different
                        // last name, an ambiguous name), a minor entered with someone else's email never gets
                        // that email or phone: the parent's phone on the child is what makes family check-in
                        // show a second family.
                        bool withholdContactInfo = addToHousehold || ( contactOwnerFound && isMinor );

                        person = new Person();
                        person.FirstName = firstName;
                        person.LastName = lastName;
                        person.IsEmailActive = true;
                        person.SetBirthDate( birthdate );
                        birthDateFilledFromForm = birthdate.HasValue;
                        if ( !withholdContactInfo )
                        {
                            person.Email = email;
                        }
                        person.EmailPreference = EmailPreference.EmailAllowed;
                        person.RecordTypeValueId = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.PERSON_RECORD_TYPE_PERSON.AsGuid() ).Id;
                        if ( dvcConnectionStatus != null )
                        {
                            person.ConnectionStatusValueId = dvcConnectionStatus.Id;
                        }
                        if ( dvcRecordStatus != null )
                        {
                            person.RecordStatusValueId = dvcRecordStatus.Id;
                        }

                        if ( addToHousehold )
                        {
                            // This commits the child into the family before the requirement gate below runs,
                            // as SaveNewPerson always has: the gate needs a saved person and Rock has no clean
                            // person delete. A blocked signup therefore leaves the child in the family with the
                            // birthdate reverted; FindHouseholdMember's no-birthdate tier picks them back up on
                            // a corrected resubmit.
                            var childRoleId = GroupTypeCache.GetFamilyGroupType().Roles
                                .First( r => r.Guid == Rock.SystemGuid.GroupRole.GROUPROLE_FAMILY_MEMBER_CHILD.AsGuid() ).Id;
                            PersonService.AddPersonToFamily( person, true, householdFamilyId.Value, childRoleId, rockContext );
                        }
                        else
                        {
                            PersonService.SaveNewPerson( person, rockContext, campusId, false );
                        }
                        enteredForHouseholdMember = withholdContactInfo;
                        person = personService.Get( person.Id );
                    }

                    // If there is a valid person with a primary alias, continue
                    if ( person != null && person.PrimaryAliasId.HasValue )
                    {
                        var changes = new History.HistoryChangeList();

                        // Save the phone number differently, depending on selected phone type. Skipped for a
                        // household member entered with a parent's contact info: the phone is the parent's,
                        // and SavePhone would overwrite the child's own number of that type.
                        if ( !enteredForHouseholdMember && pnPhone.Visible && ddlPhoneType.SelectedValue == _cellPhone.Guid.ToString() )
                        {
                            SavePhone( pnPhone, person, _cellPhone.Guid, changes );
                        }
                        else if ( !enteredForHouseholdMember && pnPhone.Visible && ddlPhoneType.SelectedValue == _homePhone.Guid.ToString() )
                        {
                            SavePhone( pnPhone, person, _homePhone.Guid, changes );
                        }

                        // Save the DOB. ROCK-8790: on-file birthday is preferred and is NEVER
                        // overwritten from the signup form. Only fill BirthDate from the form when
                        // the person has none on file (brand-new person, or a matched person whose
                        // BirthDate is null), so the age check has a fallback value to evaluate.
                        if ( bpBirthdate.Visible && bpBirthdate.SelectedDate.HasValue && !person.BirthDate.HasValue )
                        {
                            person.BirthDay = bpBirthdate.SelectedDate.Value.Day;
                            person.BirthMonth = bpBirthdate.SelectedDate.Value.Month;
                            person.BirthYear = bpBirthdate.SelectedDate.Value.Year;
                            birthDateFilledFromForm = true;
                        }

                        if ( changes.Any() )
                        {
                            HistoryService.SaveChanges(
                                rockContext,
                                typeof( Person ),
                                Rock.SystemGuid.Category.HISTORY_PERSON_DEMOGRAPHIC_CHANGES.AsGuid(),
                                person.Id,
                                changes );
                        }

                        // ROCK-8790: Persist any pending Person changes BEFORE evaluating Group
                        // Requirements below. PersonMeetsGroupRequirements reads the person from the
                        // database, so a birthday just filled in from the form (only when none was on
                        // file — see above) must be committed first for the age check to read it.
                        // When the person already had an on-file birthday, none is changed here, so
                        // their existing birthday is preserved and evaluated. (A brand-new person was
                        // already committed above via SaveNewPerson; this is a no-op when clean.)
                        rockContext.SaveChanges();

                        // A child reached through the parent's email carries no contact info of their own, so
                        // leave the parent's on the request where the connector can see it.
                        string comments = tbComments.Text.Trim();
                        if ( enteredForHouseholdMember )
                        {
                            var signedUpBy = pnPhone.Visible && pnPhone.Number.IsNotNullOrWhiteSpace()
                                ? string.Format( "{0} {1}", email, pnPhone.Number.Trim() )
                                : email;
                            comments = ( comments.IsNotNullOrWhiteSpace() ? comments + Environment.NewLine : string.Empty ) + "Signed up by: " + signedUpBy;
                        }

                        // Now that we have a person, we can create the connection requests
                        int RepeaterIndex = 0;
                        foreach ( ConnectionRoleRequest roleRequest in RoleRequests )
                        {
                            var connectionRequest = new ConnectionRequest();
                            connectionRequest.PersonAliasId = person.PrimaryAliasId.Value;
                            connectionRequest.Comments = comments;
                            connectionRequest.ConnectionOpportunityId = opportunity.Id;
                            connectionRequest.ConnectionState = ConnectionState.Active;
                            connectionRequest.ConnectionStatusId = defaultStatusId;
                            connectionRequest.CampusId = campusId;
                            connectionRequest.ConnectorPersonAliasId = opportunity.GetDefaultConnectorPersonAliasId( campusId );
                            if ( campusId.HasValue &&
                                opportunity.ConnectionOpportunityCampuses != null )
                            {
                                var campus = opportunity.ConnectionOpportunityCampuses
                                    .Where( c => c.CampusId == campusId.Value )
                                    .FirstOrDefault();
                                if ( campus != null )
                                {
                                    connectionRequest.ConnectorPersonAliasId = campus.DefaultConnectorPersonAliasId;
                                }
                            }

                            if ( !BuildConnectionRequest( rockContext, connectionRequest, opportunity, RepeaterIndex, person, firstName, enteredForHouseholdMember, birthDateFilledFromForm ) )
                            {
                                return;
                            }

                            if ( !connectionRequest.IsValid )
                            {
                                // Controls will show warnings
                                return;
                            }

                            connectionRequestService.Add( connectionRequest );

                            RepeaterIndex++;
                        }

                        rockContext.SaveChanges();

                        var mergeFields = new Dictionary<string, object>();
                        mergeFields.Add( "Opportunity", new ConnectionOpportunityService( rockContext ).Get( PageParameter( "OpportunityId" ).AsInteger() ) );
                        mergeFields.Add( "CurrentPerson", CurrentPerson );
                        mergeFields.Add( "Person", person );

                        lResponseMessage.Text = GetAttributeValue( "LavaTemplate" ).ResolveMergeFields( mergeFields );
                        lResponseMessage.Visible = true;

                        if ( ( ( LinkButton ) sender ).Text == "Connect and Add Another" )
                        {
                            ShowDetail( opportunityId, true );
                            AddGroupMemberAttributes( rockContext );
                            pnlSignup.Visible = true;
                        }
                        else
                        {
                            pnlSignup.Visible = false;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Handles the Click event of the btnCancel control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void btnCancel_Click( object sender, EventArgs e )
        {
            NavigateToParentPage();
        }

        #endregion

        #region Methods

        /// <summary>
        /// Shows the detail.
        /// </summary>
        /// <param name="opportunityId">The opportunity identifier.</param>
        public void ShowDetail( int opportunityId )
        {
            ShowDetail( opportunityId, false );
        }


        /// <summary>
        /// Shows the detail.
        /// </summary>
        /// <param name="opportunityId">The opportunity identifier.</param>
        /// <param name="addAnother">Is this a request to add Another person?  If so always show a blank form.</param>
        public void ShowDetail( int opportunityId, Boolean addAnother )
        {
            using ( var rockContext = CreateRockContext() )
            {
                BindPhoneTypeDropdown();
                
                var opportunity = LoadOpportunity( rockContext, opportunityId );
                if ( !IsOpenForSignup( opportunity ) )
                {
                    pnlSignup.Visible = false;
                    ShowError( "Incorrect Opportunity Type", opportunity == null ? "The requested opportunity does not exist." : "This opportunity isn't taking signups right now." );
                    return;
                }

                // load campus dropdown
                var campuses = CampusCache.All().Where( c => ( c.IsActive ?? false ) && opportunity.ConnectionOpportunityCampuses.Any( o => o.CampusId == c.Id ) ).ToList();
                cpCampus.Campuses = campuses;
                cpCampus.Visible = campuses.Any();

                if ( campuses.Any() )
                {
                    cpCampus.SetValue( campuses.First().Id );
                }

                pnlSignup.Visible = true;

                if ( !string.IsNullOrWhiteSpace( opportunity.IconCssClass ) )
                {
                    lIcon.Text = string.Format( "<i class='{0}' ></i>", opportunity.IconCssClass );
                }
                var mergeFields = new Dictionary<string, object>();
                mergeFields.Add( "Opportunity", new ConnectionOpportunityService( rockContext ).Get( PageParameter( "OpportunityId" ).AsInteger() ) );
                mergeFields.Add( "CurrentPerson", CurrentPerson );
                lTitle.Text = opportunity.Name;
                btnConnect.Text = GetAttributeValue( "ConnectButtonText" );

                divPhone.Visible = pnPhone.Visible = divPhoneType.Visible = ddlPhoneType.Visible = GetAttributeValue( "DisplayPhone" ).AsBoolean();
                divBirthdate.Visible = bpBirthdate.Visible = GetAttributeValue( "DisplayBirthdate" ).AsBoolean();
                tbComments.Visible = GetAttributeValue( "DisplayComments" ).AsBoolean();

                if ( tbComments.Visible == true )
                {
                    tbComments.Label = GetAttributeValue( "Commentlabeltext" ).ResolveMergeFields( mergeFields );
                    tbComments.Required = GetAttributeValue( "CommentsRequired" ).AsBoolean();
                }

                var waiverText = GetAttributeValue( "WaiverText" );
                if ( !string.IsNullOrWhiteSpace( waiverText ) )
                {
                    lWaiverText.Text = waiverText.ResolveMergeFields( mergeFields );
                    lWaiverText.Visible = true;
                }
                else
                {
                    lWaiverText.Visible = false;
                }

                // If any of these aren't showing then set the width to be a bit wider on the columns
                if ( !( divPhone.Visible && divBirthdate.Visible ) )
                {
                    divPhone.RemoveCssClass( "col-md-4" );
                    divPhone.AddCssClass( "col-md-6" );
                    divPhoneType.RemoveCssClass( "col-md-4" );
                    divPhoneType.AddCssClass( "col-md-6" );
                    divBirthdate.RemoveCssClass( "col-md-4" );
                    divBirthdate.AddCssClass( "col-md-6" );
                }

                Person registrant = null;

                if ( RockPage.PageParameter( "PersonGuid" ) != null )
                {
                    Guid? personGuid = RockPage.PageParameter( "PersonGuid" ).AsGuidOrNull();

                    if ( personGuid.HasValue )
                    {
                        registrant = new PersonService( rockContext ).Get( personGuid.Value );
                    }
                }

                if ( registrant == null && CurrentPerson != null )
                {
                    registrant = CurrentPerson;
                }

                if ( addAnother == true )
                {

                    tbFirstName.Text = null;
                    tbLastName.Text = null;
                    tbEmail.Text = null;
                    bpBirthdate.SelectedDate = null;
                    pnPhone.Number = null;
                    pnPhone.CountryCode = null;
                }
                else if ( registrant != null )
                {
                    tbFirstName.Text = registrant.FirstName.EncodeHtml();
                    tbLastName.Text = registrant.LastName.EncodeHtml();
                    tbEmail.Text = registrant.Email.EncodeHtml();
                    bpBirthdate.SelectedDate = registrant.BirthDate;

                    if ( pnPhone.Visible )
                    {
                        var cellPhoneNumber = registrant.PhoneNumbers.Where( p => p.NumberTypeValueId == _cellPhone.Id ).FirstOrDefault();
                        var homePhoneNumber = registrant.PhoneNumbers.Where( p => p.NumberTypeValueId == _homePhone.Id ).FirstOrDefault();

                        // Prefer cell phone if it exists, otherwise use home phone
                        if ( cellPhoneNumber != null && _cellPhone != null )
                        {
                            pnPhone.Number = cellPhoneNumber.NumberFormatted;
                            pnPhone.CountryCode = cellPhoneNumber.CountryCode;
                            ddlPhoneType.SelectedValue = _cellPhone.Guid.ToString();
                        }
                        else if ( homePhoneNumber != null && _homePhone != null )
                        {
                            pnPhone.Number = homePhoneNumber.NumberFormatted;
                            pnPhone.CountryCode = homePhoneNumber.CountryCode;
                            ddlPhoneType.SelectedValue = _homePhone.Guid.ToString();
                        }
                    }

                    var campus = registrant.GetCampus();
                    if ( campus != null )
                    {
                        cpCampus.SelectedCampusId = campus.Id;
                    }
                }
                else
                {
                    // set the campus to the context
                    if ( GetAttributeValue( "EnableCampusContext" ).AsBoolean() )
                    {
                        var campusEntityType = EntityTypeCache.Get( "Rock.Model.Campus" );
                        var contextCampus = RockPage.GetCurrentContext( campusEntityType ) as Campus;

                        if ( contextCampus != null )
                        {
                            cpCampus.SelectedCampusId = contextCampus.Id;
                        }
                    }
                }

                if ( ( !string.IsNullOrEmpty( PageParameter( "CampusId" ) ) && opportunity.ConnectionOpportunityCampuses.Any( o => o.CampusId == PageParameter( "CampusId" ).AsInteger() ) )
                    || ( !string.IsNullOrEmpty( PageParameter( "Campus" ) ) && opportunity.ConnectionOpportunityCampuses.Any( o => o.Campus.Guid == PageParameter( "Campus" ).AsGuidOrNull() ) ) )
                {
                    if ( PageParameter( "Campus" ).AsGuidOrNull().HasValue )
                    {
                        cpCampus.SetValue( CampusCache.Get( PageParameter( "Campus" ).AsGuid() ).Id );
                        ltCampus.Text = CampusCache.Get( PageParameter( "Campus" ).AsGuid() ).Name;
                    }
                    else
                    {
                        cpCampus.SetValue( PageParameter( "CampusId" ).AsInteger() );
                        ltCampus.Text = CampusCache.Get( PageParameter( "CampusId" ).AsInteger() ).Name;
                    }
                    cpCampus.CssClass = "hidden";
                    cpCampus.Label = null;
                    ltCampus.Visible = true;
                }


                // Role
                rptGroupRoleAttributes.DataSource = RoleRequests;
                rptGroupRoleAttributes.DataBind();
                int repeaterIndex = 0;
                foreach ( ConnectionRoleRequest roleRequest in RoleRequests )
                {
                    if ( opportunity.ConnectionOpportunityGroupConfigs.Where( gc => gc.GroupMemberRoleId == roleRequest.GroupTypeRoleId || gc.GroupMemberRole.Guid.ToString() == roleRequest.GroupTypeRole ).Any() )
                    {
                        var groupConfig = opportunity.ConnectionOpportunityGroupConfigs.Where( gc => gc.GroupMemberRoleId == roleRequest.GroupTypeRoleId || gc.GroupMemberRole.Guid.ToString() == roleRequest.GroupTypeRole ).FirstOrDefault();
                        ( ( Literal ) ( rptGroupRoleAttributes.Items[repeaterIndex].FindControl( "ltRole" ) ) ).Text = groupConfig.GroupType.Name + " - " + groupConfig.GroupMemberRole.Name;
                        ( ( Literal ) ( rptGroupRoleAttributes.Items[repeaterIndex].FindControl( "ltRole" ) ) ).Visible = true;

                    }
                    repeaterIndex++;
                }


                // show debug info

                if ( GetAttributeValue( "EnableDebug" ).AsBoolean() && IsUserAuthorized( Authorization.EDIT ) )
                {
                    lDebug.Visible = true;
                    lDebug.Text = mergeFields.lavaDebugInfo();
                }
            }
        }

        /// <summary>
        /// An email found on adults in more families than this is shared or a placeholder (none@none.com)
        /// and says nothing about which family the registrant belongs to. Two allows for separated parents.
        /// </summary>
        private const int MaxOwnerFamilies = 2;

        /// <summary>
        /// Finds the registrant among the family members of whoever owns the entered email, for a signup
        /// where someone (usually a parent) entered their own email for another person. Only the email
        /// identifies the family: this form is anonymous, and a phone number is too easy to know.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="firstName">The entered first name, matched against first or nick name.</param>
        /// <param name="lastName">The entered last name.</param>
        /// <param name="birthdate">The entered birthdate. A person whose birthdate on file is neither the same nor a likely typo of it is never matched. Without one, only non-adults are matched.</param>
        /// <param name="email">The entered email.</param>
        /// <param name="householdFamilyId">The family a new registrant should join: set only when nobody in the owner's families matched, the adults who own the email share exactly one family, someone there has the entered last name, nobody there has the entered first name, and nobody anywhere in Rock has the entered name and birthdate.</param>
        /// <param name="contactOwnerFound">Whether the entered email belongs to someone in a family, so a new minor is known to have been entered with someone else's contact info.</param>
        /// <returns>The single matching family member, or null.</returns>
        private Person FindHouseholdMember( RockContext rockContext, string firstName, string lastName, DateTime? birthdate, string email, out int? householdFamilyId, out bool contactOwnerFound )
        {
            householdFamilyId = null;
            contactOwnerFound = false;
            if ( email.IsNullOrWhiteSpace() )
            {
                return null;
            }

            var familyGroupTypeId = GroupTypeCache.GetFamilyGroupType().Id;
            var adultRoleGuid = Rock.SystemGuid.GroupRole.GROUPROLE_FAMILY_MEMBER_ADULT.AsGuid();
            var personService = new PersonService( rockContext );
            var groupMemberService = new GroupMemberService( rockContext );

            // The owner only identifies the family; nothing is written to them, so their account
            // protection profile does not matter here. It does for whoever is reused below.
            var ownerIds = personService.Queryable()
                .Where( p => p.Email == email )
                .Select( p => p.Id )
                .ToList();
            if ( !ownerIds.Any() )
            {
                return null;
            }

            var ownerMemberships = groupMemberService.Queryable()
                .Where( m => ownerIds.Contains( m.PersonId ) &&
                    m.Group.GroupTypeId == familyGroupTypeId &&
                    !m.Group.IsArchived )
                .Select( m => new { m.GroupId, IsAdult = m.GroupRole.Guid == adultRoleGuid } )
                .ToList();
            if ( !ownerMemberships.Any() )
            {
                return null;
            }
            contactOwnerFound = true;

            var ownerFamilyIds = ownerMemberships.Select( m => m.GroupId ).Distinct().ToList();
            if ( ownerFamilyIds.Count > MaxOwnerFamilies )
            {
                return null;
            }

            // Like FindPersons, never reuse someone whose account protection profile keeps them out of
            // duplicate matching, or an anonymous post could attach a signup to a person with a login.
            // High and Extreme are skipped whatever Security Settings say: that list can be emptied.
            var ignoredProfiles = new SecuritySettingsService().SecuritySettings.AccountProtectionProfilesForDuplicateDetectionToIgnore;
            var highProtection = Rock.Utility.Enums.AccountProtectionProfile.High;

            // Name comparisons below run in memory, so they must ignore case the way the SQL collation does.
            var familyMemberships = groupMemberService.Queryable()
                .Where( m => ownerFamilyIds.Contains( m.GroupId ) && !m.Person.IsDeceased )
                .Select( m => new { m.GroupId, m.Person } )
                .ToList();

            var candidates = familyMemberships
                .Select( m => m.Person )
                .GroupBy( p => p.Id )
                .Select( g => g.First() )
                .Where( p => p.AccountProtectionProfile < highProtection &&
                    !ignoredProfiles.Contains( p.AccountProtectionProfile ) &&
                    ( NameEquals( p.FirstName, firstName ) || NameEquals( p.NickName, firstName ) ) &&
                    NameEquals( p.LastName, lastName ) )
                .ToList();

            if ( birthdate.HasValue )
            {
                // Parents often mistype a child's birthdate. Prefer an exact match, then no birthdate on
                // file, then one where two of year, month and day agree. A minor is only matched to an
                // adult on an exact birthdate.
                var isMinor = birthdate.Value > RockDateTime.Today.AddYears( -18 );
                var inexactCandidates = candidates.Where( p => !isMinor || p.AgeClassification != AgeClassification.Adult ).ToList();

                var sameBirthdate = candidates.Where( p => p.BirthDate == birthdate.Value ).ToList();

                // A family already holding two identical copies of a child (same name and birthdate) would
                // otherwise be ambiguous and get a third. Reuse the oldest copy. Only the exact tier gets
                // this; the other two are guesses.
                if ( sameBirthdate.Count > 1 &&
                    sameBirthdate.All( p => NameEquals( p.FirstName, sameBirthdate[0].FirstName ) && NameEquals( p.LastName, sameBirthdate[0].LastName ) ) )
                {
                    sameBirthdate = new List<Person> { sameBirthdate.OrderBy( p => p.Id ).First() };
                }

                var noBirthdate = inexactCandidates.Where( p => !p.BirthDate.HasValue ).ToList();
                var nearBirthdate = inexactCandidates.Where( p => p.BirthDate.HasValue && IsLikelyBirthdateTypo( p.BirthDate.Value, birthdate.Value ) ).ToList();

                candidates = sameBirthdate.Any() ? sameBirthdate : noBirthdate.Any() ? noBirthdate : nearBirthdate;
            }
            else
            {
                // With no birthdate to tell them apart, a same-named adult (John Sr.) is never reused for
                // a child (John Jr.) entered with the family's email.
                candidates = candidates.Where( p => p.AgeClassification != AgeClassification.Adult ).ToList();
            }

            var adultFamilyIds = ownerMemberships
                .Where( m => m.IsAdult )
                .Select( m => m.GroupId )
                .Distinct()
                .ToList();

            // A new child is only placed when nobody in the owner's families came close (an ambiguous
            // match keeps the old behavior) and the owning adults share exactly one family.
            if ( candidates.Count == 0 && birthdate.HasValue && adultFamilyIds.Count == 1 )
            {
                // Only place a new child where someone shares their last name and nobody already has their
                // first name (more likely an existing member whose birthdate was mistyped).
                var householdId = adultFamilyIds[0];
                var householdMembers = familyMemberships
                    .Where( m => m.GroupId == householdId )
                    .Select( m => m.Person )
                    .ToList();

                if ( householdMembers.Any( p => NameEquals( p.LastName, lastName ) ) &&
                    !householdMembers.Any( p => NameEquals( p.FirstName, firstName ) || NameEquals( p.NickName, firstName ) ) )
                {
                    // A grandparent or adult sibling shares the last name too, so make sure the child does not
                    // already exist elsewhere (same name and exact birthdate) before creating a copy here.
                    var existsElsewhere = personService.Queryable()
                        .Any( p => ( p.FirstName == firstName || p.NickName == firstName ) &&
                            p.LastName == lastName &&
                            p.BirthDate == birthdate.Value );

                    if ( !existsElsewhere )
                    {
                        householdFamilyId = householdId;
                    }
                }
            }

            return candidates.Count == 1 ? candidates[0] : null;
        }

        private static bool NameEquals( string onFile, string entered )
        {
            return string.Equals( onFile, entered, StringComparison.OrdinalIgnoreCase );
        }

        /// <summary>
        /// Whether two different birthdates agree on two of year, month and day, the usual shape of a typo.
        /// </summary>
        private static bool IsLikelyBirthdateTypo( DateTime onFile, DateTime entered )
        {
            var matchingParts = ( onFile.Year == entered.Year ? 1 : 0 ) +
                ( onFile.Month == entered.Month ? 1 : 0 ) +
                ( onFile.Day == entered.Day ? 1 : 0 );

            return matchingParts >= 2;
        }

        private void SavePhone( PhoneNumberBox phoneNumberBox, Person person, Guid phoneTypeGuid, History.HistoryChangeList changes )
        {
            var numberType = DefinedValueCache.Get( phoneTypeGuid );
            if ( numberType != null )
            {
                var phone = person.PhoneNumbers.FirstOrDefault( p => p.NumberTypeValueId == numberType.Id );
                string oldPhoneNumber = phone != null ? phone.NumberFormattedWithCountryCode : string.Empty;
                string newPhoneNumber = PhoneNumber.CleanNumber( phoneNumberBox.Number );

                if ( newPhoneNumber != string.Empty )
                {
                    if ( phone == null )
                    {
                        phone = new PhoneNumber();
                        person.PhoneNumbers.Add( phone );
                        phone.NumberTypeValueId = numberType.Id;
                    }
                    else if ( CurrentPerson == null || CurrentPerson.Id != person.Id )
                    {
                        // A number already on file is never replaced from the anonymous form. Name and
                        // email are enough to be matched here, and an overwritten mobile would redirect
                        // passwordless sign-in. Only the signed-in person may change their own number;
                        // everyone else's goes through My Account or staff.
                        return;
                    }
                    else
                    {
                        oldPhoneNumber = phone.NumberFormattedWithCountryCode;
                    }
                    phone.CountryCode = PhoneNumber.CleanNumber( phoneNumberBox.CountryCode );
                    phone.Number = newPhoneNumber;

                    History.EvaluateChange(
                        changes,
                        string.Format( "{0} Phone", numberType.Value ),
                        oldPhoneNumber,
                        phone.NumberFormattedWithCountryCode );
                }

            }
        }

        /// <summary>
        /// Fills in a new connection request's placement and group member attribute values from the role request at
        /// the given index, after checking the signup-blocking group requirements of the placement group. Returns false
        /// when a requirement blocks the signup; the message is then shown and nothing should be saved.
        /// </summary>
        protected bool BuildConnectionRequest( RockContext rockContext, ConnectionRequest connectionRequest, ConnectionOpportunity opportunity, int requestIndex, Person person, string firstName, bool enteredForHouseholdMember, bool birthDateFilledFromForm )
        {
            ApplyPlacement( connectionRequest, opportunity, requestIndex );

            // ROCK-8790: Enforce the assigned role's Group Requirements at signup — but
            // OPT-IN per requirement type, per block instance. This block is shared across
            // ~30+ signup instances; only Group Requirement Types explicitly named in the
            // "Signup-Blocking Requirement Types" setting hard-block a signup at the form.
            // Blank => block nothing, so every other instance is unaffected by default and
            // its requirements still evaluate/pass through onto the connection request.
            var blockingRequirementTypeNames = ( GetAttributeValue( "SignupBlockingRequirementTypes" ) ?? string.Empty )
                .Split( ',' )
                .Select( n => n.Trim() )
                .Where( n => !string.IsNullOrWhiteSpace( n ) )
                .ToList();

            // The person prospect has already been created/matched and committed above, so
            // requirement DataViews/SQL evaluate against the person's persisted data (including
            // any birthday just filled in from the form — see the SaveChanges above). If any
            // listed requirement for this group + role is not met, hard-block the submit BEFORE
            // rockContext.SaveChanges() so that no ConnectionRequest (and nothing downstream)
            // is created for an ineligible volunteer.
            if ( blockingRequirementTypeNames.Any() && connectionRequest.AssignedGroupId.HasValue )
            {
                var assignedGroup = LoadAssignedGroup( rockContext, connectionRequest.AssignedGroupId.Value );
                if ( assignedGroup != null )
                {
                    // Personalize the block message: "[Name] isn't eligible for the [Role] role — [reason]."
                    // The message renders in lRequirementBlockMessage (just above the submit buttons),
                    // NOT lResponseMessage (top), which is reserved for the normal connect response.
                    // HTML-encode every data-derived value interpolated into the alert-danger
                    // markup below (name / role / requirement labels) so values containing
                    // &, ', or < don't break the markup. .EncodeHtml() is Rock's string
                    // extension (via using Rock;) and is null-safe. Literal markup in the
                    // format strings (the div wrapper, <br />) stays un-encoded.
                    // Someone reached through their family is named as entered: the nickname on
                    // file would tell an anonymous poster something they did not type.
                    var registrantName = enteredForHouseholdMember
                        ? firstName.EncodeHtml()
                        : ( !string.IsNullOrWhiteSpace( person.NickName ) ? person.NickName : person.FirstName ).EncodeHtml();
                    var assignedRoleName = connectionRequest.AssignedGroupMemberRoleId.HasValue
                        ? GetRoleName( rockContext, connectionRequest.AssignedGroupMemberRoleId.Value ).EncodeHtml()
                        : null;
                    var roleClause = !string.IsNullOrWhiteSpace( assignedRoleName )
                        ? string.Format( "the {0} role", assignedRoleName )
                        : "this role";

                    List<string> blockingMessages;
                    try
                    {
                        blockingMessages = CheckGroupRequirements( rockContext, assignedGroup, person.Id, connectionRequest.AssignedGroupMemberRoleId )
                            .Where( r =>
                                r.GroupRequirement != null &&
                                r.GroupRequirement.GroupRequirementType != null &&
                                // The explicit name allowlist (case-insensitive) is the intent
                                // control, so a listed type gates regardless of its
                                // MustMeetRequirementToAddMember flag (that filter is intentionally
                                // dropped). The non-Manual guard stays so a mistakenly-listed Manual
                                // type can't blanket-block every new signup (Manual returns NotMet
                                // for anyone with no GroupMember row).
                                blockingRequirementTypeNames.Contains( r.GroupRequirement.GroupRequirementType.Name, StringComparer.OrdinalIgnoreCase ) &&
                                r.GroupRequirement.GroupRequirementType.RequirementCheckType != RequirementCheckType.Manual &&
                                // Fail closed: block on NotMet AND on Error (a SQL requirement
                                // that threw). Do not block on Meets/MeetsWithWarning/NotApplicable.
                                ( r.MeetsGroupRequirement == MeetsGroupRequirement.NotMet ||
                                  r.MeetsGroupRequirement == MeetsGroupRequirement.Error ) )
                            .Select( r =>
                            {
                                var requirementType = r.GroupRequirement.GroupRequirementType;
                                return ( !string.IsNullOrWhiteSpace( requirementType.NegativeLabel )
                                    ? requirementType.NegativeLabel
                                    : requirementType.Name ).EncodeHtml();
                            } )
                            .Distinct()
                            .ToList();
                    }
                    catch ( Exception ex )
                    {
                        // Fail closed: if requirement evaluation itself throws (e.g. a deleted
                        // or renamed DataView, a bad SQL filter), do NOT let the signup through.
                        // Generic message (no role/reason format).
                        ExceptionLogService.LogException( ex, System.Web.HttpContext.Current );
                        lRequirementBlockMessage.Text = string.Format(
                            "<div class='alert alert-danger'>We couldn't verify {0}'s eligibility for this role. No signup was submitted. Please try again or contact us.</div>",
                            registrantName );
                        lRequirementBlockMessage.Visible = true;

                        // ROCK-8790: revert a birthday we filled from the form this request so a
                        // corrected resubmit re-reads the form value (on-file birthday untouched).
                        if ( birthDateFilledFromForm )
                        {
                            RevertFormBirthDate( person.Id );
                        }

                        pnlSignup.Visible = true;
                        return false;
                    }

                    if ( blockingMessages.Any() )
                    {
                        string messageBody;
                        if ( blockingMessages.Count == 1 )
                        {
                            messageBody = string.Format( "{0} isn't eligible for {1} — {2}. No signup was submitted.", registrantName, roleClause, blockingMessages[0] );
                        }
                        else
                        {
                            messageBody = string.Format( "{0} isn't eligible for {1}:<br />{2}<br />No signup was submitted.", registrantName, roleClause, string.Join( "<br />", blockingMessages ) );
                        }

                        lRequirementBlockMessage.Text = string.Format(
                            "<div class='alert alert-danger'>{0}</div>",
                            messageBody );
                        lRequirementBlockMessage.Visible = true;

                        // ROCK-8790: revert a birthday we filled from the form this request so a
                        // corrected resubmit re-reads the form value (on-file birthday untouched).
                        if ( birthDateFilledFromForm )
                        {
                            RevertFormBirthDate( person.Id );
                        }

                        // Keep the signup form visible and return before SaveChanges().
                        // Any ConnectionRequest added in a prior loop iteration is discarded
                        // because SaveChanges() is never reached for this submit.
                        pnlSignup.Visible = true;
                        return false;
                    }
                }
            }

            var connectionAttributes = connectionRequest.AssignedGroupId.HasValue
                ? GetGroupMemberAttributes( rockContext, requestIndex )
                : null;

            if ( connectionAttributes != null && connectionAttributes.Keys.Any() )
            {
                var connectionDictionary = new Dictionary<string, string>();
                foreach ( var kvp in connectionAttributes )
                {
                    connectionDictionary.Add( kvp.Key, kvp.Value.Value );
                }

                connectionRequest.AssignedGroupMemberAttributeValues = connectionDictionary.ToJson();
            }

            return true;
        }

        /// <summary>
        /// Creates the database context for a signup.
        /// </summary>
        protected virtual RockContext CreateRockContext()
        {
            return new RockContext();
        }

        /// <summary>
        /// Loads a connection opportunity by Id.
        /// </summary>
        protected virtual ConnectionOpportunity LoadOpportunity( RockContext rockContext, int opportunityId )
        {
            return new ConnectionOpportunityService( rockContext ).Get( opportunityId );
        }

        /// <summary>
        /// Loads a placement group by Id.
        /// </summary>
        protected virtual Group LoadAssignedGroup( RockContext rockContext, int groupId )
        {
            return new GroupService( rockContext ).Get( groupId );
        }

        /// <summary>
        /// The name of a group role, or null when there is no such role.
        /// </summary>
        protected virtual string GetRoleName( RockContext rockContext, int groupRoleId )
        {
            return new GroupTypeRoleService( rockContext ).Get( groupRoleId )?.Name;
        }

        /// <summary>
        /// Evaluates the person's group requirements for the group and role.
        /// </summary>
        protected virtual IEnumerable<GroupRequirementStatus> CheckGroupRequirements( RockContext rockContext, Group group, int personId, int? groupRoleId )
        {
            return group.PersonMeetsGroupRequirements( rockContext, personId, groupRoleId );
        }

        /// <summary>
        /// Whether the opportunity takes signups: it exists, and both it and its connection type are active.
        /// </summary>
        protected static bool IsOpenForSignup( ConnectionOpportunity opportunity )
        {
            return opportunity != null &&
                opportunity.IsActive &&
                opportunity.ConnectionType != null &&
                opportunity.ConnectionType.IsActive;
        }

        /// <summary>
        /// Sets the connection request's group, role and member status from the role request at the given
        /// index, or leaves them unset when that request has no placement on this opportunity.
        /// </summary>
        protected void ApplyPlacement( ConnectionRequest connectionRequest, ConnectionOpportunity opportunity, int requestIndex )
        {
            var placement = ResolvePlacement( opportunity, RoleRequests[requestIndex] );
            if ( placement.HasValue )
            {
                connectionRequest.AssignedGroupId = placement.Value.GroupId;
                connectionRequest.AssignedGroupMemberRoleId = placement.Value.GroupMemberRoleId;
                connectionRequest.AssignedGroupMemberStatus = placement.Value.GroupMemberStatus;
            }
        }

        /// <summary>
        /// The group, role and member status a role request places the person with on this opportunity: the
        /// group must exist, be active, not be archived and not be a security role, and the opportunity must
        /// have a group config for the group's type and the requested role (its member status is used). The
        /// group must also be on the opportunity's group list unless a group config of the group's type on the
        /// opportunity uses all groups of that type.
        /// Returns null otherwise.
        /// </summary>
        protected (int GroupId, int GroupMemberRoleId, GroupMemberStatus GroupMemberStatus)? ResolvePlacement( ConnectionOpportunity opportunity, ConnectionRoleRequest roleRequest )
        {
            if ( opportunity == null || roleRequest == null || roleRequest.GroupId <= 0 || roleRequest.GroupTypeRoleId <= 0 )
            {
                return null;
            }

            var group = LoadGroup( roleRequest.GroupId );
            if ( group == null || !group.IsActive || group.IsArchived || group.IsSecurityRoleOrSecurityGroupType() )
            {
                return null;
            }

            var groupConfig = opportunity.ConnectionOpportunityGroupConfigs
                .FirstOrDefault( gc => gc.GroupTypeId == group.GroupTypeId && gc.GroupMemberRoleId == roleRequest.GroupTypeRoleId );
            if ( groupConfig == null )
            {
                return null;
            }

            var usesAllGroupsOfType = opportunity.ConnectionOpportunityGroupConfigs
                .Any( gc => gc.GroupTypeId == group.GroupTypeId && gc.UseAllGroupsOfType );
            if ( !usesAllGroupsOfType && !opportunity.ConnectionOpportunityGroups.Any( og => og.GroupId == group.Id ) )
            {
                return null;
            }

            return (group.Id, roleRequest.GroupTypeRoleId, groupConfig.GroupMemberStatus);
        }

        /// <summary>
        /// Loads a group type role by Guid.
        /// </summary>
        protected virtual GroupTypeRole LoadGroupTypeRole( Guid groupTypeRoleGuid )
        {
            return new GroupTypeRoleService( new RockContext() ).Get( groupTypeRoleGuid );
        }

        /// <summary>
        /// Loads a group by Id, archived groups included.
        /// </summary>
        protected virtual Group LoadGroup( int groupId )
        {
            using ( var rockContext = new RockContext() )
            {
                return new GroupService( rockContext ).Get( groupId );
            }
        }

        private void ShowError( string title, string message )
        {
            nbErrorMessage.Title = title;
            nbErrorMessage.Text = string.Format( "<p>{0}</p>", message );
            nbErrorMessage.NotificationBoxType = NotificationBoxType.Danger;
            nbErrorMessage.Visible = true;
        }

        protected override void CreateChildControls()
        {
            AddGroupMemberAttributes();
        }

        private void AddGroupMemberAttributes( RockContext rockContext = null )
        {
            // ROCK-8710: phFormAttributes is a page-level placeholder (outside the repeater), so it is not rebuilt by the repeater's DataBind the way the old per-role phAttributes was. Clear it before (re)adding controls, or the "Connect and Add Another" flow — which re-invokes ShowDetail + AddGroupMemberAttributes on the same postback — stacks duplicate Form-key controls (duplicate IDs → ViewState/control-tree errors).
            phFormAttributes.Controls.Clear();

            // Group
            if ( RoleRequests.Count > 0 && rptGroupRoleAttributes.Items.Count > 0 )
            {
                if ( rockContext == null )
                {
                    rockContext = new RockContext();
                }
                var viewStateAttributes = new List<Dictionary<string, string>>();
                var RepeaterIndex = 0;
                foreach ( var roleRequest in RoleRequests )
                {
                    var hdnGroupId = ( ( HiddenField ) ( rptGroupRoleAttributes.Items[RepeaterIndex].FindControl( "hdnGroupId" ) ) );
                    var phAttributes = ( ( PlaceHolder ) ( rptGroupRoleAttributes.Items[RepeaterIndex].FindControl( "phAttributes" ) ) );
                    hdnGroupId.Value = roleRequest.GroupId.ToString();

                    var groupMember = NewAttributeMember( rockContext, hdnGroupId.Value.AsInteger() );
                    if ( groupMember != null )
                    {
                        // Group Attributes
                        var formKeys = GetAttributeValues( "FormKeys" );
                        var urlKeys = UrlKeys;

                        // Store URL Keys into the ViewState
                        var viewStateAttribute = new Dictionary<string, string>();
                        foreach ( string urlKey in urlKeys )
                        {
                            if ( roleRequest.Attributes != null && roleRequest.Attributes.ContainsKey( urlKey ) && !string.IsNullOrEmpty( roleRequest.Attributes[urlKey] ) && groupMember.Attributes.ContainsKey( urlKey ) )
                            {
                                // URL values apply only to attributes of the field types in UrlValueFieldTypes; for any
                                // other attribute the URL value is ignored, as if the link did not include that key.
                                if ( !UrlValueFieldTypes.Contains( groupMember.Attributes[urlKey].FieldType?.Guid ?? Guid.Empty ) )
                                {
                                    continue;
                                }

                                groupMember.SetAttributeValue( urlKey, roleRequest.Attributes[urlKey] );
                                viewStateAttribute.Add( urlKey, roleRequest.Attributes[urlKey] );
                            }
                        }
                        viewStateAttributes.Add( viewStateAttribute );

                        Helper.AddDisplayControls( groupMember, phAttributes, groupMember.Attributes.Where( a => !urlKeys.Contains( a.Key, StringComparer.OrdinalIgnoreCase ) ).Select( a => a.Key ).ToList(), true, false );
                        // ROCK-8710: render the editable Form-key controls below the Waiver Text (phFormAttributes lives outside the repeater, after lWaiverText) instead of inline with the per-role display controls in phAttributes.
                        // ROCK-8710: phFormAttributes is a single shared placeholder, so only render the Form-key edit controls for the first role. Multi-role Form-key support would require a per-role placeholder inside the repeater item (with the waiver moved in) — tracked as a follow-up. For single-role opportunities (the current food-pack use) this is a no-op guard.
                        if ( RepeaterIndex == 0 )
                        {
                            Helper.AddEditControls( "", formKeys, groupMember, phFormAttributes, tbLastName.ValidationGroup, false, new List<String>() );
                        }

                    }
                    else
                    {
                        // Keep one entry per role request so each request's values stay at its own index.
                        viewStateAttributes.Add( new Dictionary<string, string>() );
                    }
                    RepeaterIndex++;
                }
                ViewState.Add( "SelectedAttributes", viewStateAttributes );
                SaveViewState();
            }
        }


        protected virtual Dictionary<string, AttributeValueCache> GetGroupMemberAttributes( RockContext rockContext = null, int RepeaterIndex = 0 )
        {
            // Group
            if ( RoleRequests.Count > 0 )
            {
                if ( rockContext == null )
                {
                    rockContext = new RockContext();
                }

                var hdnGroupId = ( ( HiddenField ) ( rptGroupRoleAttributes.Items[RepeaterIndex].FindControl( "hdnGroupId" ) ) );
                // Values are returned only when the form's group for this request is the request's own group.
                if ( hdnGroupId.Value.AsInteger() != RoleRequests[RepeaterIndex].GroupId )
                {
                    return null;
                }
                hdnGroupId.Value = RoleRequests[RepeaterIndex].GroupId.ToString();

                var groupMember = NewAttributeMember( rockContext, hdnGroupId.Value.AsInteger() );
                if ( groupMember != null )
                {
                    // ROCK-8710: Form-key edit controls now render into phFormAttributes (below the Waiver Text, outside the repeater), so read submitted values back from there. Must stay in sync with the AddEditControls target above, or submitted Form-key values silently stop saving.
                    // ROCK-8710: single-role only — this loops per RepeaterIndex but reads the one shared phFormAttributes, so role 2+ would read role 1's values. Multi-role Form-key support is a follow-up (see AddGroupMemberAttributes).
                    Helper.GetEditValues( phFormAttributes, groupMember );

                    var readonlyAttributes = ( List<Dictionary<string, string>> ) ViewState["SelectedAttributes"];
                    if ( readonlyAttributes != null && readonlyAttributes.Count > RepeaterIndex && readonlyAttributes[RepeaterIndex].Keys.Count > 0 )
                    {
                        foreach ( var kvp in readonlyAttributes[RepeaterIndex] )
                        {
                            // Same field type rule as AddGroupMemberAttributes, checked against this member's attribute.
                            if ( groupMember.AttributeValues.ContainsKey( kvp.Key ) && UrlValueFieldTypes.Contains( groupMember.Attributes[kvp.Key].FieldType?.Guid ?? Guid.Empty ) )
                            {
                                groupMember.AttributeValues[kvp.Key].Value = kvp.Value;
                            }
                        }
                    }
                    return groupMember.AttributeValues;
                }
            }
            return null;
        }

        #endregion


        public class ConnectionRoleRequest
        {
            public int GroupId { get; set; }

            public int GroupTypeRoleId { get; set; }

            public string GroupTypeRole { get; set; }

            public Dictionary<string, string> Attributes { get; set; }
        }

        /// <summary>
        /// The group member attribute field types that take a value from the URL ("Group Member Attribute Keys - URL").
        /// </summary>
        private static readonly HashSet<Guid> UrlValueFieldTypes = new HashSet<Guid>
        {
            Rock.SystemGuid.FieldType.DEFINED_VALUE.AsGuid(),
            Rock.SystemGuid.FieldType.CAMPUS.AsGuid(),
            Rock.SystemGuid.FieldType.CAMPUSES.AsGuid(),
            Rock.SystemGuid.FieldType.SINGLE_SELECT.AsGuid(),
            Rock.SystemGuid.FieldType.MULTI_SELECT.AsGuid(),
            Rock.SystemGuid.FieldType.TEXT.AsGuid(),
            Rock.SystemGuid.FieldType.SCHEDULE.AsGuid(),
            Rock.SystemGuid.FieldType.SCHEDULES.AsGuid(),
            Rock.SystemGuid.FieldType.LOCATION.AsGuid()
        };

        /// <summary>
        /// Returns a new, unsaved member of the given group with the group's member attributes loaded, or null
        /// when there is no such group.
        /// </summary>
        protected virtual GroupMember NewAttributeMember( RockContext rockContext, int groupId )
        {
            var group = new GroupService( rockContext ).Get( groupId );
            if ( group == null )
            {
                return null;
            }

            // Make a fake group member so we can load some attributes.
            GroupMember groupMember = new GroupMember();
            groupMember.Group = group;
            groupMember.GroupId = group.Id;
            groupMember.LoadAttributes();
            return groupMember;
        }
    }
}