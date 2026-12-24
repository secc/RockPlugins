<%@ Page Language="C#" %>
<!-- #include file="common.inc" -->
<%@ Import Namespace="Rock.Jobs" %>
<script runat="server">
    // Runs scheduled jobs on made-up data and prints what they changed and what they would send.
    // Add ?case=<part of a name> to run fewer, &trace=1 for full exceptions.

    protected void Page_Load( object sender, EventArgs e )
    {
        RequireLocalTestSite();
        _forgetAfterEachCase = true;
        AttendanceReminderCases();
        MedicationCases();
        RecurringCommunicationCases();
        InactivePeopleCases();
        WorkflowCases();
        RelationshipCases();
        ResetScheduleCases();
        FirstAttendanceCases();
    }

    #region Running a job

    /// <summary>Runs the job with the given settings, the way Rock's scheduler does, and prints its result.</summary>
    private void Run<T>( Dictionary<string, string> settings = null ) where T : RockJob, new()
    {
        var row = Save( new ServiceJob { Name = "Upgrade check", Class = typeof( T ).FullName, CronExpression = "0 0 0 1 1 ? 2099", IsActive = false, NotificationStatus = JobNotificationStatus.None } );
        Rock.Attribute.Helper.UpdateAttributes( typeof( T ), EntityTypeCache.Get( typeof( ServiceJob ) ).Id, "Class", typeof( T ).FullName );
        using ( var db = new RockContext() )
        {
            var saved = new ServiceJobService( db ).Get( row.Id );
            saved.LoadAttributes( db );
            foreach ( var setting in settings ?? new Dictionary<string, string>() )
            {
                if ( !saved.Attributes.ContainsKey( setting.Key ) )
                {
                    throw new Exception( "No setting '" + setting.Key + "'. It has: " + string.Join( ", ", saved.Attributes.Keys ) );
                }

                // Rock 19 runs the query behind a SQL dropdown on a second connection when the setting is saved.
                var attribute = saved.Attributes[setting.Key];
                using ( var qualifiers = new RockContext() )
                {
                    var list = new AttributeQualifierService( qualifiers ).Queryable().FirstOrDefault( q => q.AttributeId == attribute.Id && q.Key == "values" && q.Value.Contains( "SELECT" ) );
                    if ( list != null )
                    {
                        list.Value = setting.Value;
                        qualifiers.SaveChanges();
                        AttributeCache.Remove( attribute.Id );
                    }
                }
            }

            saved.LoadAttributes( db );
            ( settings ?? new Dictionary<string, string>() ).ToList().ForEach( s => saved.SetAttributeValue( s.Key, s.Value ) );
            saved.SaveAttributeValues( db );
            StopIfTransactionEnded();

            // The case added its data behind the cache's back. Start clean, as a real run would.
            ForgetRolledBackRows();
            var job = new T();
            typeof( RockJob ).GetProperty( "ServiceJobId" ).SetValue( job, row.Id );
            typeof( RockJob ).GetProperty( "ServiceJob", BindingFlags.Instance | BindingFlags.NonPublic ).SetValue( job, saved );
            try
            {
                job.Execute();
            }
            catch ( RockJobWarningException ex )
            {
                Out( "warning", ex.Message );
            }

            // Ids and times differ on every run.
            Out( "result", System.Text.RegularExpressions.Regex.Replace( job.Result ?? "", @"\d+/\d+/\d{4} \d+:\d+:\d+ [AP]M|\d{3,}", "#" ).Trim() );
        }
    }

    private static Rock.Model.Group AddGroup( string name, int groupTypeId, int? parentId = null, int? scheduleId = null )
    {
        return Save( new Rock.Model.Group { Name = name, GroupTypeId = groupTypeId, ParentGroupId = parentId, ScheduleId = scheduleId, IsActive = true } );
    }

    private static void AddMember( Rock.Model.Group group, Person person, bool isLeader )
    {
        var role = GroupTypeCache.Get( group.GroupTypeId ).Roles.First( r => r.IsLeader == isLeader );
        Save( new GroupMember { GroupId = group.Id, PersonId = person.Id, GroupRoleId = role.Id, GroupMemberStatus = GroupMemberStatus.Active } );
    }

    private static SystemPhoneNumber AddSystemPhone()
    {
        var phone = Save( new SystemPhoneNumber { Name = "Upgrade check", Number = "+15025550100", IsActive = true, IsSmsEnabled = true } );
        SystemPhoneNumberCache.Clear();
        return phone;
    }

    private static Schedule AddSchedule( string start, string rule )
    {
        return Save( new Schedule { Name = "Upgrade check", iCalendarContent = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nDTSTART:" + start + "\r\nDURATION:PT1H\r\nRRULE:" + rule + "\r\nEND:VEVENT\r\nEND:VCALENDAR" } );
    }

    private static Attendance AddAttendance( int? groupId, int? scheduleId, DateTime start, Person person, bool kioskOnly = false )
    {
        var occurrence = Save( new AttendanceOccurrence { GroupId = groupId, ScheduleId = scheduleId, OccurrenceDate = start.Date } );
        var session = kioskOnly ? Save( new AttendanceCheckInSession() ) : null;
        return Save( new Attendance { OccurrenceId = occurrence.Id, PersonAliasId = person.PrimaryAliasId, StartDateTime = start, DidAttend = true, AttendanceCheckInSessionId = session == null ? ( int? ) null : session.Id } );
    }

    #endregion

    private void AttendanceReminderCases()
    {
        Action<string, string> run = ( name, sendUsing ) => Case( name, () => WithCapturedMessages( () =>
        {
            var type = Save( new GroupType { Name = "Upgrade check", TakesAttendance = true, AllowedScheduleTypes = ScheduleType.Weekly } );
            Save( new GroupTypeRole { GroupTypeId = type.Id, Name = "Leader", IsLeader = true } );
            Save( new GroupTypeRole { GroupTypeId = type.Id, Name = "Member" } );
            var email = Save( new SystemCommunication
            {
                Title = "Upgrade check", From = "from@example.com", FromName = "Check", Subject = "Attendance for {{ Group.Name }}",
                Body = "Hi {{ Person.NickName }}, {{ Group.Name }} met at {{ Occurrence | Date:'HH:mm' }}.", SMSMessage = "{{ Person.NickName }}: {{ Group.Name }} {{ Occurrence | Date:'HH:mm' }}", SmsFromSystemPhoneNumberId = AddSystemPhone().Id
            } );
            var number = 0;
            Func<string, int, Rock.Model.Group> addGroup = ( groupName, daysAgo ) =>
            {
                number++;
                var schedule = Save( new Schedule { WeeklyDayOfWeek = RockDateTime.Today.AddDays( -daysAgo ).DayOfWeek, WeeklyTimeOfDay = new TimeSpan( 9, 30, 0 ) } );
                var group = AddGroup( groupName, type.Id, null, schedule.Id );
                AddMember( group, AddPerson( "Leader" + number, "Upgradecheck", "leader" + number + "@example.com", "502555011" + number ), true );
                return group;
            };

            addGroup( "Nothing entered", 0 );
            addGroup( "Met two days ago", 2 );
            addGroup( "Met yesterday", 1 );
            var entered = addGroup( "Attendance entered", 0 );
            AddAttendance( entered.Id, entered.ScheduleId, RockDateTime.Today.AddHours( 9.5 ), AddPerson( "Attendee", "Upgradecheck" ) );
            var kiosk = addGroup( "Only kiosk check-ins", 0 );
            AddAttendance( kiosk.Id, kiosk.ScheduleId, RockDateTime.Today.AddHours( 9.5 ), AddPerson( "Kiosk", "Upgradecheck" ), true );
            var didNotMeet = addGroup( "Did not meet", 0 );
            Save( new AttendanceOccurrence { GroupId = didNotMeet.Id, ScheduleId = didNotMeet.ScheduleId, OccurrenceDate = RockDateTime.Today, DidNotOccur = true } );
            Run<org.secc.Jobs.SendAttendanceReminderForCheckIns>( new Dictionary<string, string> { { "GroupType", type.Guid.ToString() }, { "SystemEmail", email.Guid.ToString() }, { "SendReminders", "2" }, { "SendUsingConfiguration", sendUsing } } );
        } ) );
        run( "attendance reminders by email", "1" );
        run( "attendance reminders by SMS", "2" );
    }

    private void MedicationCases()
    {
        Case( "medication reminders", () => WithCapturedMessages( () =>
        {
            const string MatrixTemplate = "d2ed9b3d-309a-4a70-bda4-2c090acd1384";
            const string ScheduleType = "81b51822-50d7-4be6-a462-04077405bb7e";
            AttributeMatrixTemplate template;
            DefinedType scheduleType;
            using ( var db = new RockContext() )
            {
                template = new AttributeMatrixTemplateService( db ).Get( MatrixTemplate.AsGuid() );
                scheduleType = new DefinedTypeService( db ).Get( ScheduleType.AsGuid() );
            }

            if ( template != null || scheduleType != null )
            {
                throw new Exception( "This site already has the medication setup. Use a copy that does not." );
            }

            template = Save( new AttributeMatrixTemplate { Guid = MatrixTemplate.AsGuid(), Name = "Upgrade check", IsActive = true } );
            scheduleType = Save( new DefinedType { Guid = ScheduleType.AsGuid(), Name = "Upgrade check", FieldTypeId = FieldTypeCache.Get( Rock.SystemGuid.FieldType.TEXT.AsGuid() ).Id } );
            var reminderTime = AddAttribute( typeof( DefinedValue ), "ReminderTime", Rock.SystemGuid.FieldType.TIME, "DefinedTypeId", scheduleType.Id.ToString() );
            var breakfast = Save( new DefinedValue { DefinedTypeId = scheduleType.Id, Value = "Breakfast", Order = 0 } );
            SetValue( reminderTime, breakfast.Id, "00:00:00" );
            var scheduleKey = AddAttribute( typeof( AttributeMatrixItem ), "Schedule", Rock.SystemGuid.FieldType.TEXT, "AttributeMatrixTemplateId", template.Id.ToString() );
            var activeKey = AddAttribute( typeof( AttributeMatrixItem ), "MedicationActive", Rock.SystemGuid.FieldType.BOOLEAN, "AttributeMatrixTemplateId", template.Id.ToString() );
            var checkin = AddAttribute( typeof( Person ), "LastMedicationCheckin", Rock.SystemGuid.FieldType.DATE_TIME );
            var medications = AddAttribute( typeof( Person ), "Medications", Rock.SystemGuid.FieldType.TEXT );

            var smallGroup = GroupTypeCache.Get( Rock.SystemGuid.GroupType.GROUPTYPE_SMALL_GROUP.AsGuid() ).Id;
            var parent = AddGroup( "Camp", smallGroup );
            var cabin = AddGroup( "Cabin", smallGroup, parent.Id );
            var list = AddGroup( "Text list", smallGroup );
            var texter = AddPerson( "Texter", "Upgradecheck", "texter@example.com", "5025550121" );
            var emailer = AddPerson( "Emailer", "Upgradecheck", "emailer@example.com", "5025550122" );
            AddMember( cabin, texter, true );
            AddMember( cabin, emailer, true );
            AddMember( list, texter, false );

            // Name, days since medication check-in, is the medication active (null = never answered)
            foreach ( var camper in new[] { Tuple.Create( "Current", 1, ( string ) null ), Tuple.Create( "Active", 1, "True" ), Tuple.Create( "Stopped", 1, "False" ), Tuple.Create( "Lastyear", 300, "True" ) } )
            {
                var person = AddPerson( camper.Item1, "Upgradecheck" );
                AddMember( cabin, person, false );
                var matrix = Save( new AttributeMatrix { AttributeMatrixTemplateId = template.Id } );
                var item = Save( new AttributeMatrixItem { AttributeMatrixId = matrix.Id } );
                SetValue( scheduleKey, item.Id, breakfast.Guid.ToString() );
                if ( camper.Item3 != null )
                {
                    SetValue( activeKey, item.Id, camper.Item3 );
                }

                SetValue( medications, person.Id, matrix.Guid.ToString() );
                SetValue( checkin, person.Id, RockDateTime.Now.AddDays( -camper.Item2 ).ToString( "o" ) );
            }

            var message = Save( new SystemCommunication
            {
                Title = "Upgrade check", From = "from@example.com", FromName = "Check", Subject = "{{ MedicationScheduleName }}",
                Body = "Hi {{ LeaderFirstName }}, {{ StudentCount }} by {{ MessageType }}", SMSMessage = "{{ LeaderFirstName }}: {{ StudentCount }} {{ MedicationScheduleName }}", SmsFromSystemPhoneNumberId = AddSystemPhone().Id
            } );
            Run<org.secc.Jobs.GroupLeaderMedicationNotifications>( new Dictionary<string, string> { { "ParentGroup", parent.Guid.ToString() }, { "CommunicationListId", list.Id.ToString() }, { "MedicationCheckinDays", "14" }, { "CommunicationTemplate", message.Guid.ToString() } } );
        } ) );
    }

    private void RecurringCommunicationCases()
    {
        foreach ( var type in new[] { CommunicationType.Email, CommunicationType.SMS, CommunicationType.RecipientPreference } )
        {
            var communicationType = type;
            Case( "recurring communication, " + type, () =>
            {
                using ( var db = new RockContext() )
                {
                    // Keep the site's own rows out of it.
                    new org.secc.RecurringCommunications.Model.RecurringCommunicationService( db ).Queryable().ToList().ForEach( c => c.LastRunDateTime = RockDateTime.Now );
                    db.SaveChanges();
                }

                var emailer = AddPerson( "Emailer", "Upgradecheck", "emailer@example.com", "5025550131" );
                var texter = AddPerson( "Texter", "Upgradecheck", "texter@example.com", "5025550132" );
                using ( var db = new RockContext() )
                {
                    new PersonService( db ).Get( texter.Id ).CommunicationPreference = CommunicationType.SMS;
                    db.SaveChanges();
                }

                var filter = Save( new DataViewFilter { ExpressionType = FilterExpressionType.GroupAll } );
                Save( new DataViewFilter { ParentId = filter.Id, ExpressionType = FilterExpressionType.Filter, EntityTypeId = EntityTypeCache.Get( "Rock.Reporting.DataFilter.PropertyFilter" ).Id, Selection = "[\"Property_LastName\",\"1\",\"Upgradecheck\"]" } );
                var view = Save( new DataView { Name = "Upgrade check", EntityTypeId = EntityTypeCache.Get( typeof( Person ) ).Id, DataViewFilterId = filter.Id } );
                var recurring = Save( new org.secc.RecurringCommunications.Model.RecurringCommunication
                {
                    Name = "Upgrade check", DataViewId = view.Id, ScheduleId = AddSchedule( "20200101T000000", "FREQ=DAILY" ).Id, CommunicationType = communicationType, FromName = "Check", FromEmail = "from@example.com",
                    Subject = "Subject", EmailBody = "Body", SMSBody = "Text", SmsFromSystemPhoneNumberId = AddSystemPhone().Id
                } );
                for ( var i = 0; i < 2; i++ )
                {
                    // The second run is the same day, so it must send nothing.
                    Run<org.secc.RecurringCommunications.Jobs.SendRecurringCommunications>();
                }

                using ( var db = new RockContext() )
                {
                    foreach ( var c in new CommunicationService( db ).Queryable().Where( c => c.Name == recurring.Name ).ToList() )
                    {
                        Out( "communication", string.Join( " | ", c.CommunicationType, c.Status, c.FromName, c.FromEmail, c.Subject, c.Message, c.SMSMessage, c.SmsFromSystemPhoneNumber == null ? "(no number)" : c.SmsFromSystemPhoneNumber.Number ) );
                        c.Recipients.Select( r => r.PersonAlias.Person.NickName + " by " + r.MediumEntityType.FriendlyName + ", " + r.Status ).OrderBy( r => r ).ToList().ForEach( r => Out( "recipient", r ) );
                    }
                }
            } );
        }
    }

    private void InactivePeopleCases()
    {
        Case( "turn communications off, then back on", () =>
        {
            var overrides = Save( new DefinedType { Name = "Upgrade check", FieldTypeId = FieldTypeCache.Get( Rock.SystemGuid.FieldType.TEXT.AsGuid() ).Id } );
            var person = AddPerson( "Ina", "Upgradecheck", "ina@example.com", "5025550141" );
            Action<string> setStatus = status =>
            {
                using ( var db = new RockContext() )
                {
                    var p = new PersonService( db ).Get( person.Id );
                    p.RecordStatusValueId = ValueId( status );
                    if ( status == Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_INACTIVE )
                    {
                        p.RecordStatusReasonValueId = ValueId( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_REASON_NO_ACTIVITY );
                    }

                    db.SaveChanges();
                }
            };
            Action<string> describe = when =>
            {
                using ( var db = new RockContext() )
                {
                    var p = new PersonService( db ).Get( person.Id );
                    Out( when, p.EmailPreference + ", sms " + string.Join( ",", p.PhoneNumbers.Select( n => n.IsMessagingEnabled ) ) + ", remembered " + new DefinedValueService( db ).Queryable().Count( v => v.DefinedTypeId == overrides.Id ) );
                }
            };
            var settings = new Dictionary<string, string> { { "InactiveCommunicationOverridesDefinedType", overrides.Guid.ToString() }, { "LookbackDays", "1" }, { "DryRun", "True" } };
            setStatus( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_INACTIVE );
            Run<org.secc.Jobs.DisableCommunicationsForInactivePeople>( settings );
            describe( "after a dry run" );
            settings["DryRun"] = "False";
            Run<org.secc.Jobs.DisableCommunicationsForInactivePeople>( settings );
            describe( "after turning off" );
            settings.Remove( "LookbackDays" );
            Run<org.secc.Jobs.RestoreCommunicationsForReactivatedPeople>( settings );
            describe( "still inactive" );
            setStatus( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_ACTIVE );
            Run<org.secc.Jobs.RestoreCommunicationsForReactivatedPeople>( settings );
            describe( "active again" );
        } );
    }

    private void WorkflowCases()
    {
        Func<string, WorkflowType> addType = personKey =>
        {
            var type = Save( new WorkflowType { Name = "Upgrade check", WorkTerm = "Check", IsActive = true, IsPersisted = true } );
            Save( new WorkflowActivityType { WorkflowTypeId = type.Id, Name = "Start", IsActive = true, IsActivatedWithWorkflow = true } );
            if ( personKey != null )
            {
                AddAttribute( typeof( Rock.Model.Workflow ), personKey, Rock.SystemGuid.FieldType.PERSON, "WorkflowTypeId", type.Id.ToString() );
            }

            return type;
        };
        Func<WorkflowType, string, int, string, Person, int> add = ( type, name, ageMinutes, personKey, person ) =>
        {
            using ( var db = new RockContext() )
            {
                var workflow = Rock.Model.Workflow.Activate( WorkflowTypeCache.Get( type.Id ), name, db );
                workflow.CreatedDateTime = RockDateTime.Now.AddMinutes( -ageMinutes );
                new WorkflowService( db ).Add( workflow );
                db.SaveChanges();
                if ( personKey != null )
                {
                    workflow.LoadAttributes( db );
                    workflow.SetAttributeValue( personKey, person.PrimaryAlias.Guid.ToString() );
                    workflow.SaveAttributeValues( db );
                }

                return workflow.Id;
            }
        };
        Action<int> describe = id =>
        {
            using ( var db = new RockContext() )
            {
                var w = new WorkflowService( db ).Get( id );
                Out( w.Name, w.Status + ", completed " + w.CompletedDateTime.HasValue + ", open activities " + w.Activities.Count( a => a.CompletedDateTime == null ) );
            }
        };

        Case( "complete old workflows", () =>
        {
            var type = addType( null );
            var ids = new[] { add( type, "Old", 120, null, null ), add( type, "New", 5, null, null ), add( addType( null ), "Other type", 120, null, null ) };
            Run<org.secc.Jobs.CompleteWorkflows>( new Dictionary<string, string> { { "WorkflowTypes", type.Guid.ToString() }, { "CloseStatus", "Timed out" }, { "ExpirationAge", "60" }, { "ExpirationCalcLastUsed", "False" } } );
            ids.ToList().ForEach( describe );
        } );
        Case( "close pastoral workflows of people who died", () =>
        {
            var alive = AddPerson( "Alive", "Upgradecheck" );
            var deceased = AddPerson( "Deceased", "Upgradecheck" );
            using ( var db = new RockContext() )
            {
                var p = new PersonService( db ).Get( deceased.Id );
                p.IsDeceased = true;
                p.RecordStatusValueId = ValueId( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_INACTIVE );
                p.RecordStatusReasonValueId = ValueId( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_REASON_DECEASED );
                db.SaveChanges();
            }

            var hospital = addType( "PersonToVisit" );
            var homebound = addType( "HomeboundPerson" );
            var ids = new[] { add( hospital, "Hospital, alive", 5, "PersonToVisit", alive ), add( hospital, "Hospital, deceased", 5, "PersonToVisit", deceased ), add( homebound, "Homebound, deceased", 5, "HomeboundPerson", deceased ) };
            var settings = new Dictionary<string, string> { { "HospitalAdmissionWorkflow", hospital.Guid.ToString() }, { "HomeboundPersonWorkflow", homebound.Guid.ToString() } };
            Run<org.secc.Jobs.CloseDeseasedPastoralWorkflows>( settings );
            ids.ToList().ForEach( describe );
            using ( var db = new RockContext() )
            {
                var reopened = new WorkflowService( db ).Get( ids[1] );
                reopened.CompletedDateTime = null;
                reopened.Status = "Active";
                db.SaveChanges();
            }

            Out( "a person reopens", "Hospital, deceased" );
            Run<org.secc.Jobs.CloseDeseasedPastoralWorkflows>( settings );
            describe( ids[1] );
        } );
    }

    private void RelationshipCases()
    {
        Case( "event check-in relationships", () =>
        {
            foreach ( var role in GroupTypeCache.Get( Rock.SystemGuid.GroupType.GROUPTYPE_KNOWN_RELATIONSHIPS.AsGuid() ).Roles.Where( r => r.Name.StartsWith( "Event " ) ) )
            {
                AddAttribute( typeof( GroupMember ), "ExpirationDateTime", Rock.SystemGuid.FieldType.DATE_TIME, "GroupRoleId", role.Id.ToString() );
            }

            var registrar = AddPerson( "Registrar", "Upgradecheck" );
            var friend = AddPerson( "Friend", "Upgradecheck" );
            var template = Save( new RegistrationTemplate { Name = "Upgrade check", Description = "", IsActive = true } );
            var instance = Save( new RegistrationInstance { Name = "Upgrade check", RegistrationTemplateId = template.Id, IsActive = true } );
            var registration = Save( new Registration { RegistrationInstanceId = instance.Id, PersonAliasId = registrar.PrimaryAliasId, FirstName = "R", LastName = "U", ConfirmationEmail = "r@example.com" } );
            foreach ( var person in new[] { registrar, friend } )
            {
                Save( new RegistrationRegistrant { RegistrationId = registration.Id, RegistrationTemplateId = template.Id, PersonAliasId = person.PrimaryAliasId } );
            }

            Action<string> describe = when =>
            {
                using ( var db = new RockContext() )
                {
                    var ids = new[] { registrar.Id, friend.Id };
                    foreach ( var m in new GroupMemberService( db ).Queryable().Where( m => ids.Contains( m.PersonId ) && m.GroupRole.Name.StartsWith( "Event " ) ).ToList().OrderBy( m => m.GroupRole.Name ) )
                    {
                        m.LoadAttributes( db );
                        Out( when, m.Person.NickName + " | " + m.GroupRole.Name + " | " + m.GetAttributeValue( "ExpirationDateTime" ).AsDateTime() );
                    }
                }
            };
            foreach ( var expires in new[] { "2035-01-02T03:04:00", "2020-01-02T03:04:00" } )
            {
                Run<org.secc.Jobs.Event.AddEventCanCheckinRelationships>( new Dictionary<string, string> { { "RegistrationTemplate", template.Guid.ToString() }, { "ExpirationDateTime", expires } } );
                describe( "added" );
                Run<org.secc.Jobs.RemoveEventCanCheckinRelationships>();
                describe( "after cleanup" );
                using ( var db = new RockContext() )
                {
                    var service = new GroupMemberService( db );
                    service.DeleteRange( service.Queryable().Where( m => ( m.PersonId == registrar.Id || m.PersonId == friend.Id ) && m.GroupRole.Name.StartsWith( "Event " ) ).ToList() );
                    db.SaveChanges();
                }
            }
        } );
    }

    private void ResetScheduleCases()
    {
        Case( "reopen closed check-in schedules", () =>
        {
            var schedule = AddSchedule( "20200101T093000", "FREQ=DAILY" );
            var location = Save( new Location { Name = "Upgrade check room", IsActive = true } );
            var groupLocation = Save( new GroupLocation { GroupId = AddGroup( "Upgrade check", GroupTypeCache.Get( Rock.SystemGuid.GroupType.GROUPTYPE_SMALL_GROUP.AsGuid() ).Id ).Id, LocationId = location.Id } );
            var closed = DefinedTypeCache.Get( org.secc.FamilyCheckin.Utilities.Constants.DEFINED_TYPE_DISABLED_GROUPLOCATIONSCHEDULES.AsGuid() );
            Save( new DefinedValue { DefinedTypeId = closed.Id, Value = groupLocation.Id + "|" + schedule.Id } );
            Run<org.secc.FamilyCheckin.ResetGroupLocationSchedules>();
            using ( var db = new RockContext() )
            {
                Out( "schedule back on the room", new GroupLocationService( db ).Get( groupLocation.Id ).Schedules.Any( s => s.Id == schedule.Id ) );
                Out( "still closed", new DefinedValueService( db ).Queryable().Count( v => v.DefinedTypeId == closed.Id ) );
            }
        } );
    }

    private void FirstAttendanceCases()
    {
        Case( "first attendance date", () =>
        {
            var era = AttributeCache.Get( "CE5739C5-2156-E2AB-48E5-1337C38B935E".AsGuid() );
            var eraStart = AttributeCache.Get( "A106610C-A7A1-469E-4097-9DE6400FDFC2".AsGuid() );
            var results = new[]
            {
                AddAttribute( typeof( Person ), "UpgradeCheckFirstDate", Rock.SystemGuid.FieldType.DATE, guid: "8F404727-82A5-4855-9714-62DFAB834BB2" ),
                AddAttribute( typeof( Person ), "UpgradeCheckMethod", guid: "7244EF82-FD1E-4B00-B2A1-114A79F09555" ),
                AddAttribute( typeof( Person ), "UpgradeCheckType", guid: "64C05D55-1697-4773-AE14-5C9596B71FF4" )
            };
            var attended = AddPerson( "Attended", "Upgradecheck" );
            var never = AddPerson( "Never", "Upgradecheck" );
            var people = new[] { attended, never };
            foreach ( var person in people )
            {
                SetValue( era, person.Id, "True" );
                SetValue( eraStart, person.Id, "2019-05-06T00:00:00.0000000" );
            }

            AddAttendance( null, null, new DateTime( 2018, 3, 4, 9, 30, 0 ), attended );
            AddAttendance( null, null, new DateTime( 2017, 2, 5, 9, 30, 0 ), attended );
            Run<org.secc.Jobs.SetFirstAttendanceDate>( new Dictionary<string, string> { { "Take", "100000" } } );
            using ( var db = new RockContext() )
            {
                foreach ( var person in people )
                {
                    Out( person.NickName, string.Join( " | ", results.Select( a => GetValue( a, person.Id ) ) ) );
                    foreach ( var h in new HistoryService( db ).Queryable().Where( h => h.EntityId == person.Id && h.ValueName.StartsWith( "Attendance " ) ).OrderBy( h => h.ValueName ).ToList() )
                    {
                        Out( "history", h.Verb + " " + h.ValueName + " = " + h.NewValue );
                    }
                }
            }
        } );
    }
</script>
