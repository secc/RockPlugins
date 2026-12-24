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
using System.Web;
using System.Web.UI;
using System.Web.UI.WebControls;

using Microsoft.Extensions.Logging;
using org.secc.Cms.Utility;
using org.secc.GroupManager.Model;

using Rock;
using Rock.Attribute;
using Rock.Communication;
using Rock.Data;
using Rock.Model;
using Rock.Tasks;
using Rock.Web.Cache;
using Rock.Web.UI.Controls;
using Group = Rock.Model.Group;

namespace RockWeb.Plugins.org_secc.Cms
{
    /// <summary>
    /// Block  where home group leaders can be reached from their home group displayed on the home group page.  (Home Group Web Project).
    /// </summary>
    [DisplayName( "Contact Group Leaders" )]
    [Category( "SECC > CMS" )]
    [Description( "Options to contact home group leaders." )]
    [GroupField( "Default Contact Group", "A pre-configured group (all leaders will be emailed)", false, "", "", 0, "LeaderGroup" )]
    [PersonField( "Default Recipient ", "A pre-configured person", false, "", "", 2, "DefaultRecipient" )]
    [TextField( "Subject", "The subject line for the email. <span class='tip tip-lava'></span>", true, "New Message For Your Group", "", 3 )]
    [EmailField( "From Email", "The address the notification is sent from. The visitor's name is used as the display name and the visitor's address is set as Reply-To so leaders can reply directly. Leave blank to use the Organization Email global attribute.", false, "noreply@secc.org", "", 4, "FromEmail" )]
    [CodeEditorField( "Message Body",
        Description = "The email message body. <span class='tip tip-lava'></span>",
        EditorMode = CodeEditorMode.Lava,
        EditorHeight = 400,
        IsRequired = false,
        Order = 7 )]
    [CodeEditorField( "Response Message",
        Description = "The message the user will see when they submit the form if no response page if provided. Lava merge fields are available for you to use in your message.",
        EditorMode = CodeEditorMode.Lava,
        EditorHeight = 200,
        IsRequired = false,
        DefaultValue = @"<div class=""alert alert-info"">
    Thank you for your interest in this group!
</div>",
        Order = 8 )]
    [CodeEditorField( "Error Message",
        Description = "The message the user will see when the message could not be delivered (no recipient could be resolved, or the send failed). Lava merge fields are available.",
        EditorMode = CodeEditorMode.Lava,
        EditorHeight = 200,
        IsRequired = false,
        DefaultValue = @"<div class=""alert alert-danger"">
    We were unable to deliver your message. Please try again later or contact the church office.
</div>",
        Order = 9,
        Key = "ErrorMessage" )]
    [TextField( "Submit Button Text", "The text to display for the submit button.", true, "Submit", "", 10 )]
    [TextField( "Submit Button Wrap CSS Class", "CSS class to add to the div wrapping the button.", false, "", "", 11, key: "SubmitButtonWrapCssClass" )]
    [TextField( "Submit Button CSS Class", "The CSS class add to the submit button.", false, "btn btn-primary", "", 12, key: "SubmitButtonCssClass" )]
    [BooleanField( "Save Communication History", "Should a record of this communication be saved to the recipient's profile", false, "", 14 )]
    [LavaCommandsField( "Enabled Lava Commands", "The Lava commands that should be enabled for this HTML block.", false, order: 15 )]
    [BooleanField( "Enable SMS", "Enable messages being sent by SMS when it is the user's preferred communication method.", false, order: 16 )]
    [SystemPhoneNumberField( "SMS From Number", "The SMS Phone Number that the message should come from", false, false, "86604119-a222-4b35-9cd3-1a78db1b7b17", "", order: 17 )]
    [CodeEditorField( "SMS Message Body",
        Description = "The SMS message body.",
        EditorMode = CodeEditorMode.Lava,
        EditorHeight = 200,
        IsRequired = false,
        Order = 18 )]
    [GroupTypesField( "Group Types Allowed Without A Listing", "Groups of these types can be contacted without an active publish group. The group must still be active and public.", required: false, order: 19, key: "GroupTypesWithoutListing" )]

    [Rock.Logging.RockLoggingCategory]
    public partial class ContactGroupLeaders : Rock.Web.UI.RockBlock
    {
        /// <summary>
        /// Route/query parameters that may carry a Group or PublishGroup guid. Both entity types
        /// are tried for each, because the public routes have historically named the parameter
        /// inconsistently (a PublishGroup guid arriving as {GroupGuid} sent nothing for 20 months).
        /// </summary>
        private static readonly string[] GuidParameterKeys = { "GroupGuid", "PublishGroupGuid" };

        /// <summary>
        /// Route/query parameter that may carry a PublishGroup slug. Slugs survive every edit; guids change
        /// when a Draft is published over a live listing.
        /// </summary>
        private const string SlugParameterKey = "PublishGroupSlug";

        #region Base Control Methods
        protected override void OnInit( EventArgs e )
        {
            base.OnInit( e );

            // this event gets fired after block settings are updated. it's nice to repaint the screen if these settings would alter it
            this.BlockUpdated += Block_BlockUpdated;
            this.AddConfigurationUpdateTrigger( upnlContent );
        }

        /// <summary>
        /// Raises the <see cref="E:System.Web.UI.Control.Load" /> event.
        /// </summary>
        /// <param name="e">The <see cref="T:System.EventArgs" /> object that contains the event data.</param>
        protected override void OnLoad( EventArgs e )
        {
            base.OnLoad( e );

            if ( !Page.IsPostBack )
            {
                if ( PageParameter( "c" ).AsGuidOrNull().HasValue )
                {
                    ShowCommunication();
                }
                else
                {
                    ShowForm();
                }
            }
        }

        #endregion

        #region Events

        /// <summary>
        /// Handles the BlockUpdated event of the control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void Block_BlockUpdated( object sender, EventArgs e )
        {
            ShowForm();
        }

        /// <summary>
        /// Handles the Click event of the btnSubmit control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void btnSubmit_Click( object sender, EventArgs e )
        {
            bool result = SendMessage();

            if ( result == true )
            {
                pnlContactGroupLeaders.Visible = false;
            }
            else
            {
                pnlContactGroupLeaders.Visible = true;
            }

        }

        #endregion

        #region Methods

        /// <summary>
        /// Shows the form.
        /// </summary>
        private void ShowForm()
        {
            pnlContactGroupLeaders.Visible = true;

            //Preload form
            if ( CurrentPerson != null )
            {
                tbFirstName.Text = CurrentPerson.NickName;
                tbLastName.Text = CurrentPerson.LastName;
                tbEmail.Text = CurrentPerson.Email;
            }

            //Style Submit Button
            if ( !string.IsNullOrWhiteSpace( GetAttributeValue( "SubmitButtonText" ) ) )
            {
                btnSubmit.Text = GetAttributeValue( "SubmitButtonText" );
            }

            if ( !string.IsNullOrWhiteSpace( GetAttributeValue( "SubmitButtonWrapCssClass" ) ) )
            {
                divButtonWrap.Attributes.Add( "class", GetAttributeValue( "SubmitButtonWrapCssClass" ) );
            }

            if ( !string.IsNullOrWhiteSpace( GetAttributeValue( "SubmitButtonCssClass" ) ) )
            {
                btnSubmit.CssClass = GetAttributeValue( "SubmitButtonCssClass" );
            }

            //Show captcha is available - you need to add two keys to global attributes to enable
            cpCaptcha.Visible = cpCaptcha.IsAvailable;

        }

        /// <summary>
        /// Resolves the Group and/or PublishGroup the contact form is for.
        /// </summary>
        /// <returns>true when at least one target parameter was supplied in the request (whether or not it resolved).</returns>
        private bool ResolveTargets( GroupService groupService, PublishGroupService publishGroupService, out Group group, out PublishGroup publishGroup )
        {
            group = null;
            publishGroup = null;
            bool targetRequested = false;

            foreach ( var key in GuidParameterKeys )
            {
                var value = PageParameter( key );
                if ( value.IsNullOrWhiteSpace() )
                {
                    continue;
                }

                // A malformed value still counts as a request, so a broken link is logged even when a fallback delivers.
                targetRequested = true;

                var guid = value.AsGuidOrNull();
                if ( !guid.HasValue )
                {
                    continue;
                }

                // Both parameters may be present (one Group, one PublishGroup); resolve each independently.
                if ( group == null )
                {
                    group = groupService.Get( guid.Value );
                    if ( group != null )
                    {
                        continue;
                    }
                }

                if ( publishGroup == null )
                {
                    publishGroup = publishGroupService.Get( guid.Value );
                }
            }

            if ( group == null && publishGroup == null )
            {
                var slug = ( PageParameter( SlugParameterKey ) ?? string.Empty ).Trim().ToLower();
                if ( slug.IsNotNullOrWhiteSpace() )
                {
                    targetRequested = true;

                    // New slugs are saved alphanumeric, but slugs seeded by migration 009 can keep punctuation,
                    // so match the value as given as well as its normalized form. An empty normalized form
                    // (e.g. "---") is treated as malformed rather than matched against a blank slug.
                    var normalizedSlug = slug.RemoveAllNonAlphaNumericCharacters();
                    if ( normalizedSlug.IsNotNullOrWhiteSpace() )
                    {
                        // Slug lookups only reach listings that IsListingContactable accepts (Approved, dates
                        // include today, group active, not archived and public), so a Draft or an expired row
                        // that shares a live row's slug is never picked over it.
                        var today = RockDateTime.Today;
                        publishGroup = publishGroupService.Queryable()
                            .Where( pg => ( pg.Slug == slug || pg.Slug == normalizedSlug )
                                && pg.PublishGroupStatus == PublishGroupStatus.Approved
                                && pg.StartDateTime <= today && pg.EndDateTime >= today
                                && pg.Group.IsActive && !pg.Group.IsArchived && pg.Group.IsPublic )
                            .OrderByDescending( pg => pg.Id )
                            .FirstOrDefault();
                    }
                }
            }

            return targetRequested;
        }

        /// <summary>
        /// A group's leaders may be contacted when the group is active, not archived and public, and it has an
        /// active publish group or its type is in the "Group Types Allowed Without A Listing" setting.
        /// </summary>
        private bool IsGroupContactable( Group group, PublishGroupService publishGroupService )
        {
            var today = RockDateTime.Today;
            bool hasActiveListing = publishGroupService.Queryable()
                .Where( pg => pg.GroupId == group.Id )
                .ToList()
                .Any( pg => pg.PublishGroupStatus == PublishGroupStatus.Approved && pg.WasActive( today ) );
            bool groupTypeAllowed = GetAttributeValue( "GroupTypesWithoutListing" ).SplitDelimitedValues().AsGuidList().Contains( group.GroupType.Guid );

            return ContactTargetRules.IsGroupReachable( group.IsActive, group.IsArchived, group.IsPublic, hasActiveListing, groupTypeAllowed );
        }

        /// <summary>
        /// A publish group may be contacted when it is Approved, its dates include today, and its group is
        /// active, not archived and public.
        /// </summary>
        private static bool IsListingContactable( PublishGroup publishGroup )
        {
            var group = publishGroup.Group;
            return ContactTargetRules.IsListingReachable(
                publishGroup.PublishGroupStatus == PublishGroupStatus.Approved,
                publishGroup.WasActive( RockDateTime.Today ),
                group != null,
                group != null && group.IsActive,
                group != null && group.IsArchived,
                group != null && group.IsPublic );
        }

        /// <summary>
        /// Adds a person to the email or SMS recipient list based on preference,
        /// skipping (and remembering) anyone with no usable address.
        /// </summary>
        private void AddRecipient( Person person, bool allowSMS, List<Person> emailRecipients, List<Person> smsRecipients, List<string> skipped, string sourceLabel )
        {
            if ( person == null )
            {
                skipped.Add( $"{sourceLabel}: no person record" );
                return;
            }

            var phoneNumber = person.PhoneNumbers?.GetFirstSmsNumber();
            if ( allowSMS && person.CommunicationPreference == CommunicationType.SMS && phoneNumber.IsNotNullOrWhiteSpace() )
            {
                smsRecipients.Add( person );
                return;
            }

            if ( person.Email.IsNotNullOrWhiteSpace() )
            {
                emailRecipients.Add( person );
                return;
            }

            skipped.Add( $"{sourceLabel}: {person.FullName} (PersonId {person.Id}) has no email" );
        }

        /// <summary>
        /// Sends the email.
        /// </summary>
        private bool SendMessage()
        {
            // Check the captcha before any lookup or logging, so bot posts don't add log entries.
            if ( cpCaptcha.IsAvailable && !cpCaptcha.IsResponseValid() )
            {
                lResponse.Visible = true;
                pnlContactGroupLeaders.Visible = true;
                lResponse.Text = "<div class='alert alert-danger'>You appear to be a computer. Check the box above and then click Submit.</div>";
                return false;
            }

            var firstName = ContactFormInput.CleanName( tbFirstName.Text );
            var lastName = ContactFormInput.CleanName( tbLastName.Text );
            string email;
            if ( !ContactFormInput.TryGetEmail( tbEmail.Text, out email ) )
            {
                lResponse.Visible = true;
                pnlContactGroupLeaders.Visible = true;
                lResponse.Text = "<div class='alert alert-danger'>Enter a valid email address and then click Submit.</div>";
                return false;
            }

            var rockContext = new RockContext();
            var personAliasService = new PersonAliasService( rockContext );
            var groupService = new GroupService( rockContext );
            var publishGroupService = new PublishGroupService( rockContext );
            bool allowSMS = GetAttributeValue( "EnableSMS" ).AsBoolean();
            var mergeFields = Rock.Lava.LavaHelper.GetCommonMergeFields( this.RockPage, this.CurrentPerson );

            List<Person> emailRecipients = new List<Person>();
            List<Person> smsRecipients = new List<Person>();
            List<string> skippedRecipients = new List<string>();

            // get group and/or publish group from url
            Group group;
            PublishGroup publishGroup;
            bool targetRequested = ResolveTargets( groupService, publishGroupService, out group, out publishGroup );

            // A target that can't be contacted is handled like one that didn't resolve: the fallbacks below apply.
            if ( group != null && !IsGroupContactable( group, publishGroupService ) )
            {
                group = null;
            }

            if ( publishGroup != null && !IsListingContactable( publishGroup ) )
            {
                publishGroup = null;
            }

            bool targetUnresolved = targetRequested && group == null && publishGroup == null;

            // group route: every active leader
            if ( group != null )
            {
                var leaders = GetGroupLeaders( group );
                if ( !leaders.Any() )
                {
                    skippedRecipients.Add( $"group {group.Id} has no active leaders" );
                }

                foreach ( var leader in leaders )
                {
                    AddRecipient( leader, allowSMS, emailRecipients, smsRecipients, skippedRecipients, $"leader of group {group.Id}" );
                }
            }

            // publish group route: the published contact email, else the contact person
            if ( publishGroup != null )
            {
                if ( publishGroup.ContactEmail.IsNotNullOrWhiteSpace() )
                {
                    emailRecipients.Add( new Person { Email = publishGroup.ContactEmail.Trim() } );
                }
                else
                {
                    var contactPerson = publishGroup.ContactPersonAlias?.Person;
                    AddRecipient( contactPerson, allowSMS, emailRecipients, smsRecipients, skippedRecipients, $"contact person of publish group {publishGroup.Id} (alias {publishGroup.ContactPersonAliasId})" );
                }
            }

            bool usedFallback = false;
            string fallbackKey = null;

            if ( !emailRecipients.Any() && !smsRecipients.Any() )
            {
                Guid defaultRecipient = this.GetAttributeValue( "DefaultRecipient" ).AsGuid();
                if ( defaultRecipient != Guid.Empty )
                {
                    var defaultPerson = personAliasService.GetPerson( defaultRecipient );
                    AddRecipient( defaultPerson, allowSMS, emailRecipients, smsRecipients, skippedRecipients, "Default Recipient" );
                    usedFallback = emailRecipients.Any() || smsRecipients.Any();
                    fallbackKey = "dr:" + defaultRecipient;
                }
            }

            if ( !emailRecipients.Any() && !smsRecipients.Any() )
            {
                Guid defaultGroupGuid = GetAttributeValue( "LeaderGroup" ).AsGuid();
                if ( defaultGroupGuid != Guid.Empty )
                {
                    var defaultGroup = groupService.Get( defaultGroupGuid );
                    foreach ( var leader in GetGroupLeaders( defaultGroup ) )
                    {
                        AddRecipient( leader, allowSMS, emailRecipients, smsRecipients, skippedRecipients, "Default Contact Group leader" );
                    }
                    usedFallback = emailRecipients.Any() || smsRecipients.Any();
                    fallbackKey = "dg:" + defaultGroupGuid;
                }
            }

            mergeFields.Add( "NickName", firstName );
            mergeFields.Add( "LastName", lastName );
            mergeFields.Add( "Phone", tbPhone.Text );
            mergeFields.Add( "Email", email );
            mergeFields.Add( "PublishGroup", publishGroup );
            // Existing Message Body templates use {{ Group.Name }}; make that work on the publish group route too.
            mergeFields.Add( "Group", group ?? publishGroup?.Group );
            mergeFields.Add( "Message", tbMessage.Text );
            mergeFields.Add( "FromEmail", email );
            mergeFields.Add( "FromName", firstName + " " + lastName );

            // Send limits are counted here, after the recipients are known and before the request is logged or sent;
            // only the settings warnings below are written earlier. A fallback that delivered is charged too.
            var targetKeys = new List<string>();
            if ( group != null )
            {
                targetKeys.Add( "g:" + group.Id );
            }

            if ( publishGroup != null )
            {
                targetKeys.Add( "pg:" + publishGroup.Id );
            }

            if ( usedFallback )
            {
                targetKeys.Add( fallbackKey );
            }

            var limiter = ContactSendLimiter.Shared;
            bool settingsMalformed;
            var addressSettings = ContactSenderAddress.ParseSettings( GlobalAttributesCache.Value( ContactSenderAddress.SettingsAttributeKey ), out settingsMalformed );
            if ( settingsMalformed && limiter.ShouldLog( "settings" ) )
            {
                Logger.LogWarning( "ContactGroupLeaders: the SeccClientAddressSettings global attribute could not be read." );
            }
            else if ( !settingsMalformed && addressSettings == null && limiter.ShouldLog( "settings-unset" ) )
            {
                Logger.LogWarning( "ContactGroupLeaders: the SeccClientAddressSettings global attribute is not set; the per-visitor send limit is not applied." );
            }

            ContactSenderMode senderMode;
            var forwardedFor = Request.Headers["X-Forwarded-For"];
            var remoteAddr = Request.ServerVariables["REMOTE_ADDR"];
            var visitorKey = ContactSenderAddress.Visitor( forwardedFor, remoteAddr, Request.Headers["X-Azure-FDID"], addressSettings, out senderMode );
            if ( senderMode == ContactSenderMode.OutOfRange && limiter.ShouldLog( "range" ) )
            {
                Logger.LogWarning( "ContactGroupLeaders: Front Door id matched but the forwarding address is not in the configured ranges; refresh SeccClientAddressSettings." );
            }

            var backstopKey = ContactSenderAddress.LastHop( forwardedFor, remoteAddr );
            var sendLimit = limiter.TryRegister( backstopKey, visitorKey, targetKeys );
            if ( sendLimit != ContactSendResult.Allowed )
            {
                if ( limiter.ShouldLog( "refused:" + backstopKey ) )
                {
                    Logger.LogWarning( "ContactGroupLeaders: message not sent on block {BlockId} from {Address}: {Limit} reached.", BlockId, visitorKey ?? backstopKey, sendLimit );
                }

                if ( sendLimit == ContactSendResult.TargetLimit )
                {
                    ShowError( mergeFields );
                    return false;
                }

                lResponse.Visible = true;
                pnlContactGroupLeaders.Visible = true;
                lResponse.Text = "<div class='alert alert-danger'>We couldn't send your message right now. Please try again later.</div>";
                return false;
            }

            // Diagnostics that should be visible but must not flood the Exception Log on a public form.
            if ( targetUnresolved )
            {
                Logger.LogWarning( "ContactGroupLeaders: no contactable Group or PublishGroup matched the request {Url}. Fallback used: {UsedFallback}.", Request.RawUrl, usedFallback );
            }

            if ( skippedRecipients.Any() )
            {
                Logger.LogWarning( "ContactGroupLeaders: skipped {Count} recipient(s) with no usable address on {Url}: {Skipped}", skippedRecipients.Count, Request.RawUrl, skippedRecipients.AsDelimited( "; " ) );
            }

            if ( !emailRecipients.Any() && !smsRecipients.Any() )
            {
                // Nothing resolved and no fallback configured: a real failure worth an Exception Log entry.
                LogWithContext( $"ContactGroupLeaders: no recipient could be resolved for {Request.RawUrl}; message was not sent. Configure Default Recipient on block {BlockId}." );
                ShowError( mergeFields );
                return false;
            }

            var errorMessages = new List<string>();
            Exception sendException = null;
            int delivered = 0;

            if ( emailRecipients.Any() )
            {
                List<string> emailErrors;
                delivered += SendEmail( emailRecipients, mergeFields, ( firstName + " " + lastName ).Trim(), email, out emailErrors );
                errorMessages.AddRange( emailErrors );
            }

            if ( smsRecipients.Any() )
            {
                List<string> smsErrors;
                delivered += SendTextMessage( smsRecipients, mergeFields, out smsErrors, out sendException );
                errorMessages.AddRange( smsErrors );
            }

            if ( errorMessages.Any() )
            {
                LogWithContext( $"ContactGroupLeaders: send failed for {( delivered == 0 ? "every" : "some" )} recipient(s) of {Request.RawUrl} ({delivered} delivered). {errorMessages.AsDelimited( " | " )}", sendException );
            }

            // Only report failure when nobody got the message. If some recipients did, showing the error
            // would invite a resubmit that sends them a duplicate.
            if ( delivered == 0 )
            {
                ShowError( mergeFields );
                return false;
            }

            // display response message
            lResponse.Visible = true;
            pnlContactGroupLeaders.Visible = false;
            lResponse.Text = GetAttributeValue( "ResponseMessage" ).ResolveMergeFields( mergeFields, GetAttributeValue( "EnabledLavaCommands" ) );
            return true;
        }

        private void ShowError( Dictionary<string, object> mergeFields )
        {
            lResponse.Visible = true;
            pnlContactGroupLeaders.Visible = true;
            lResponse.Text = GetAttributeValue( "ErrorMessage" ).ResolveMergeFields( mergeFields, GetAttributeValue( "EnabledLavaCommands" ) );
        }

        /// <summary>
        /// Logs to the Rock exception log with the current request attached, so the
        /// entry carries the page URL (the transports log without request context).
        /// Reserved for real failures; routine diagnostics go to the Rock log.
        /// </summary>
        private void LogWithContext( string message, Exception innerException = null )
        {
            ExceptionLogService.LogException( new Exception( message, innerException ), HttpContext.Current );
        }

        /// <summary>
        /// Emails each recipient separately (the transport does this anyway) so we know exactly who received it.
        /// </summary>
        /// <returns>The number of recipients the message was delivered to.</returns>
        private int SendEmail( List<Person> emailrecipients, Dictionary<string, object> mergeFields, string visitorName, string visitorEmail, out List<string> errorMessages )
        {
            errorMessages = new List<string>();

            var enabledLavaCommands = GetAttributeValue( "EnabledLavaCommands" );
            var subject = GetAttributeValue( "Subject" );
            var body = GetAttributeValue( "MessageBody" );
            bool saveHistory = GetAttributeValue( "SaveCommunicationHistory" ).AsBoolean();
            int delivered = 0;

            foreach ( var person in emailrecipients )
            {
                var recipient = person.Id > 0
                    ? new RockEmailMessageRecipient( person, mergeFields )
                    : RockEmailMessageRecipient.CreateAnonymous( person.Email, mergeFields );

                // Send from a fixed, authenticated address so the visitor's own domain (yahoo, aol, ...) is
                // never spoofed through Mailgun. The visitor stays reachable via Reply-To. A blank From Email
                // falls back to the Organization Email inside the transport.
                var message = new RockEmailMessage();
                message.EnabledLavaCommands = enabledLavaCommands;
                message.AddRecipient( recipient );
                message.FromEmail = GetAttributeValue( "FromEmail" );
                message.FromName = visitorName;
                message.ReplyToEmail = visitorEmail;
                message.Subject = subject;
                message.Message = body;
                message.AppRoot = ResolveRockUrl( "~/" );
                message.ThemeRoot = ResolveRockUrl( "~~/" );

                // The transport's own history record would show the From address (noreply) as both sender and
                // Reply-To and lose the visitor, so the record is written below instead.
                message.CreateCommunicationRecord = false;

                List<string> sendErrors;
                if ( !message.Send( out sendErrors ) )
                {
                    errorMessages.AddRange( sendErrors.Any() ? sendErrors : new List<string> { $"Send to {recipient.EmailAddress} failed." } );
                    continue;
                }

                delivered++;

                if ( saveHistory )
                {
                    SaveEmailHistory( recipient, visitorName, visitorEmail, subject, body, enabledLavaCommands );
                }
            }

            return delivered;
        }

        /// <summary>
        /// Saves the delivered email to the recipient's communication history with the visitor as the
        /// sender (matched by email, as before) and Reply-To, which is what leaders need from the record.
        /// </summary>
        private void SaveEmailHistory( RockEmailMessageRecipient recipient, string visitorName, string visitorEmail, string subject, string body, string enabledLavaCommands )
        {
            var transaction = new Rock.Transactions.SaveCommunicationTransaction(
                recipient,
                visitorName,
                visitorEmail,
                subject.ResolveMergeFields( recipient.MergeFields, CurrentPerson, enabledLavaCommands ),
                body.ResolveMergeFields( recipient.MergeFields, CurrentPerson, enabledLavaCommands ) );
            transaction.ReplyTo = visitorEmail;
            transaction.Enqueue();
        }

        /// <returns>The number of recipients the text was queued for.</returns>
        private int SendTextMessage( List<Person> smsRecipients, Dictionary<string, object> mergeFields, out List<string> errorMessages, out Exception exception )
        {
            errorMessages = new List<string>();
            exception = null;

            // Resolve recipients before anything is persisted so a miss never leaves an orphan Communication row.
            var recipientAliasIds = smsRecipients
                .Where( p => p.PrimaryAliasId.HasValue )
                .Select( p => p.PrimaryAliasId.Value )
                .Distinct()
                .ToList();

            if ( !recipientAliasIds.Any() )
            {
                errorMessages.Add( "No SMS recipient with a person record." );
                return 0;
            }

            try
            {
                var rockContext = new RockContext();
                var communicationService = new CommunicationService( rockContext );
                var smsMediumEntityTypeId = EntityTypeCache.Get( Rock.SystemGuid.EntityType.COMMUNICATION_MEDIUM_SMS.AsGuid() ).Id;

                var communication = new Rock.Model.Communication();
                communication.Status = CommunicationStatus.Approved;
                communication.SenderPersonAliasId = CurrentPerson?.PrimaryAliasId;
                communication.EnabledLavaCommands = GetAttributeValue( "EnabledLavaCommands" );
                communication.IsBulkCommunication = false;
                communication.CommunicationType = CommunicationType.SMS;
                communication.ListGroup = null;
                communication.ListGroupId = null;
                communication.ExcludeDuplicateRecipientAddress = true;
                communication.CommunicationTemplateId = null;
                communication.FromName = mergeFields["FromName"].ToString().TrimForMaxLength( communication, "FromName" );
                communication.FromEmail = mergeFields["FromEmail"].ToString().TrimForMaxLength( communication, "FromEmail" );
                communication.Subject = GetAttributeValue( "Subject" );
                communication.Message = GetAttributeValue( "MessageBody" );

                communication.SmsFromSystemPhoneNumberId = SystemPhoneNumberCache.Get( GetAttributeValue( "SMSFromNumber" ).AsGuid() )?.Id;
                communication.SMSMessage = GetAttributeValue( "SMSMessageBody" );
                communication.FutureSendDateTime = null;

                foreach ( var aliasId in recipientAliasIds )
                {
                    communication.Recipients.Add( new CommunicationRecipient()
                    {
                        PersonAliasId = aliasId,
                        MediumEntityTypeId = smsMediumEntityTypeId,
                        AdditionalMergeValues = mergeFields
                    } );
                }

                communicationService.Add( communication );
                rockContext.SaveChanges();

                var transaction = new ProcessSendCommunication.Message();
                transaction.CommunicationId = communication.Id;
                transaction.Send();
                return recipientAliasIds.Count;
            }
            catch ( Exception ex )
            {
                // Logged once by the caller, with the page context.
                exception = ex;
                errorMessages.Add( ex.Message );
                return 0;
            }
        }

        private void ShowCommunication()
        {

            pnlViewMessage.Visible = true;

            var communicationGuid = PageParameter( "c" ).AsGuid();

            var rockContext = new RockContext();
            var communicationService = new CommunicationService( rockContext );
            var personService = new PersonService( rockContext );
            Person person = null;

            if ( PageParameter( "p" ).IsNotNullOrWhiteSpace() )
            {
                person = personService.GetByImpersonationToken( PageParameter( "p" ), true, null );
            }

            if ( person == null )
            {
                person = CurrentPerson;
            }

            var communication = communicationService.Get( communicationGuid );

            if ( communication == null || person == null || !communication.Recipients.Where( r => r.PersonAlias != null && r.PersonAlias.PersonId == person.Id ).Any() )
            {
                var message = "<div class='alert alert-info'>This message is currently unavailable</div>";
                lMessageContent.Text = message;

                return;
            }

            var recipient = communication.Recipients.Where( r => r.PersonAlias != null && r.PersonAlias.PersonId == person.Id ).FirstOrDefault();
            var mergeFields = Rock.Lava.LavaHelper.GetCommonMergeFields( null );
            mergeFields.Add( "Communication", "communication" );
            mergeFields.Add( "Person", person );

            foreach ( var mergeField in recipient.AdditionalMergeValues )
            {
                if ( !mergeFields.ContainsKey( mergeField.Key ) )
                {
                    mergeFields.Add( mergeField.Key, mergeField.Value );
                }
            }

            string body = communication.Message.ResolveMergeFields( mergeFields, communication.EnabledLavaCommands );
            body = System.Text.RegularExpressions.Regex.Replace( body, @"\[\[\s*UnsubscribeOption\s*\]\]", string.Empty );
            lMessageContent.Text = body;


            // write an 'opened' interaction
            var interactionService = new InteractionService( rockContext );

            InteractionComponent interactionComponent = new InteractionComponentService( rockContext )
                                .GetComponentByEntityId( Rock.SystemGuid.InteractionChannel.COMMUNICATION.AsGuid(),
                                    communication.Id, communication.Subject );
            rockContext.SaveChanges();

            var ipAddress = Rock.Web.UI.RockPage.GetClientIpAddress();

            var userAgent = Request.UserAgent ?? "";

            UAParser.ClientInfo client = UAParser.Parser.GetDefault().Parse( userAgent );
            var clientOs = client.OS.ToString();
            var clientBrowser = client.UA.ToString();
            var clientType = InteractionDeviceType.GetClientType( userAgent );

            interactionService.AddInteraction( interactionComponent.Id, recipient.Id, "Opened", "", recipient.PersonAliasId, RockDateTime.Now, clientBrowser, clientOs, clientType, userAgent, ipAddress, null );

            rockContext.SaveChanges();

        }


        public List<Person> GetGroupLeaders( Group group )
        {
            if ( group != null )
            {

                return group.Members
                     .Where( gm => gm.GroupMemberStatus == GroupMemberStatus.Active && gm.GroupRole.IsLeader == true )
                     .Select( gm => gm.Person )
                     .ToList();
            }
            return new List<Person>();
        }
        #endregion
    }
}
