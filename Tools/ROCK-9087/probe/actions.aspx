<%@ Page Language="C#" %>
<!-- #include file="common.inc" -->
<%@ Import Namespace="Rock.Workflow" %>
<script runat="server">
    // Runs the custom workflow actions on made-up data and prints what they did.
    // Add ?case=<part of a name> to run fewer, &trace=1 for full exceptions.

    protected void Page_Load( object sender, EventArgs e )
    {
        RequireLocalTestSite();
        SetAttributeValueCases();
        PersonCases();
        SmsCases();
        DiscountCodeCases();
        RegistrationStateCases();
        MatrixCases();
        WorkflowCases();
        ConnectionCases();
        OtherCases();
        ForgetRolledBackRows();
    }

    #region Running an action

    /// <summary>One saved workflow with one activity holding the action under test.</summary>
    private class ActionRun
    {
        public RockContext Db;
        public WorkflowAction Action;
        public Rock.Model.Workflow Workflow;
        public Dictionary<string, AttributeCache> Attributes = new Dictionary<string, AttributeCache>();

        public string Value( string key )
        {
            return Workflow.GetAttributeValue( key );
        }
    }

    /// <summary>
    /// Builds a workflow. Attributes are "Key" or "Key:fieldTypeGuid". Settings can use "@Key" for a workflow attribute's guid.
    /// </summary>
    private ActionRun Build( string actionClass, Dictionary<string, string> settings, Dictionary<string, string> attributes = null )
    {
        var run = new ActionRun { Db = new RockContext() };
        var component = ActionContainer.GetComponent( actionClass );
        if ( component == null )
        {
            throw new Exception( "Action not found: " + actionClass );
        }

        var type = Save( new WorkflowType { Name = "Upgrade check", WorkTerm = "Check", IsActive = true, IsPersisted = true } );
        foreach ( var attribute in attributes ?? new Dictionary<string, string>() )
        {
            var parts = attribute.Key.Split( ':' );
            run.Attributes[parts[0]] = AddAttribute( typeof( Rock.Model.Workflow ), parts[0], parts.Length > 1 ? parts[1] : Rock.SystemGuid.FieldType.TEXT, "WorkflowTypeId", type.Id.ToString() );
        }

        var activityType = Save( new WorkflowActivityType { WorkflowTypeId = type.Id, Name = "Start", IsActive = true, IsActivatedWithWorkflow = true } );
        var entityTypeId = EntityTypeCache.Get( component.GetType() ).Id;
        var actionType = Save( new WorkflowActionType { ActivityTypeId = activityType.Id, Name = "Action", EntityTypeId = entityTypeId, IsActionCompletedOnSuccess = true } );
        Rock.Attribute.Helper.UpdateAttributes( component.GetType(), EntityTypeCache.Get( typeof( WorkflowActionType ) ).Id, "EntityTypeId", entityTypeId.ToString() );
        using ( var db = new RockContext() )
        {
            var saved = new WorkflowActionTypeService( db ).Get( actionType.Id );
            saved.LoadAttributes( db );
            foreach ( var setting in settings )
            {
                if ( !saved.Attributes.ContainsKey( setting.Key ) )
                {
                    throw new Exception( "No setting '" + setting.Key + "'. It has: " + string.Join( ", ", saved.Attributes.Keys ) );
                }

                saved.SetAttributeValue( setting.Key, setting.Value.StartsWith( "@" ) ? run.Attributes[setting.Value.Substring( 1 )].Guid.ToString() : setting.Value );
            }

            saved.SaveAttributeValues( db );
        }

        run.Workflow = Rock.Model.Workflow.Activate( WorkflowTypeCache.Get( type.Id ), "Upgrade check workflow", run.Db );
        run.Workflow.LoadAttributes( run.Db );
        foreach ( var attribute in ( attributes ?? new Dictionary<string, string>() ).Where( a => a.Value != null ) )
        {
            run.Workflow.SetAttributeValue( attribute.Key.Split( ':' )[0], attribute.Value );
        }

        new WorkflowService( run.Db ).Add( run.Workflow );
        run.Db.SaveChanges();
        run.Workflow.SaveAttributeValues( run.Db );
        run.Action = run.Workflow.Activities.First().Actions.First();
        return run;
    }

    /// <summary>Runs the action and prints its return value and errors.</summary>
    private ActionRun Execute( ActionRun run, object entity = null )
    {
        List<string> errors;
        var result = ActionContainer.GetComponent( EntityTypeCache.Get( run.Action.ActionTypeCache.EntityTypeId ).Name ).Execute( run.Db, run.Action, entity, out errors );
        run.Db.SaveChanges();
        Out( "result", result );
        ( errors ?? new List<string>() ).ForEach( m => Out( "error", m ) );
        return run;
    }

    private static Dictionary<string, string> Map( params string[] keysAndValues )
    {
        return Enumerable.Range( 0, keysAndValues.Length / 2 ).ToDictionary( i => keysAndValues[i * 2], i => keysAndValues[i * 2 + 1] );
    }

    #endregion

    private void SetAttributeValueCases()
    {
        const string Action = "org.secc.Workflow.Registrations.SetAttributeValue";
        Case( "set attribute from Lava", () =>
        {
            var run = Execute( Build( Action,
                Map( "Attribute", "@Target", "Value", "{{ Workflow | Attribute:'Source' | Upcase }}-{{ 'a,b,c' | Split:',' | Size }}-{{ '2035-01-02' | Date:'MMM d, yyyy' }}-{{ Entity }}" ),
                Map( "Target", null, "Source", "hello" ) ), "entity text" );
            Out( "Target", run.Value( "Target" ) );
        } );
        Case( "set attribute from an attribute", () =>
            Out( "Target", Execute( Build( Action, Map( "Attribute", "@Target", "Value", "@Source" ), Map( "Target", null, "Source", "copied" ) ) ).Value( "Target" ) ) );
        Case( "set an encrypted attribute", () =>
        {
            var value = Execute( Build( Action, Map( "Attribute", "@Target", "Value", "secret" ), Map( "Target:" + Rock.SystemGuid.FieldType.ENCRYPTED_TEXT, null ) ) ).Value( "Target" );
            Out( "stored encrypted", value != "secret" );
            var once = Rock.Security.Encryption.DecryptString( value );
            Out( "encrypted twice", once != "secret" );
            Out( "decrypts to", Rock.Security.Encryption.DecryptString( once ) ?? once );
        } );
    }

    private void PersonCases()
    {
        const string Action = "org.secc.Workflow.Person.Action.GetPersonFromFields";
        Func<string, string, string, string, string, ActionRun> find = ( first, last, email, phone, matchOnly ) => Build( Action,
            Map( "FirstName", first, "LastName", last, "Email", email, "Phone", phone, "PersonAttribute", "@Person", "DefaultCampus", "@Campus", "MatchOnly", matchOnly, "MessagingEnabled", "True" ),
            Map( "Person:" + Rock.SystemGuid.FieldType.PERSON, null, "Campus:" + Rock.SystemGuid.FieldType.CAMPUS, null ) );
        Action<ActionRun> describe = run =>
        {
            using ( var db = new RockContext() )
            {
                var alias = new PersonAliasService( db ).Get( run.Value( "Person" ).AsGuid() );
                if ( alias == null )
                {
                    Out( "person", "(none)" );
                    return;
                }

                var person = alias.Person;
                Out( "person", person.FullName + " | " + person.Email + " | " + person.RecordStatusValue + " | " + person.ConnectionStatusValue );
                Out( "phones", string.Join( ", ", person.PhoneNumbers.Select( n => n.NumberTypeValue + " " + n.NumberFormatted + " sms " + n.IsMessagingEnabled ) ) );
                var groups = new GroupMemberService( db ).Queryable().Where( m => m.PersonId == person.Id ).Select( m => m.Group.GroupType.Name + " / " + m.GroupRole.Name ).ToList();
                Out( "groups", string.Join( ", ", groups.OrderBy( g => g ) ) );
            }
        };

        Case( "find an existing person", () =>
        {
            var existing = AddPerson( "Zelda", "Upgradecheck", "zelda@example.com", "5025550101" );
            var run = Execute( find( "Zelda", "Upgradecheck", "ZELDA@example.com", "", "False" ) );
            Out( "same person", run.Value( "Person" ).AsGuid() == existing.PrimaryAlias.Guid );
        } );
        Case( "match only, no match", () => describe( Execute( find( "Nobody", "Upgradecheck", "nobody@example.com", "", "True" ) ) ) );
        Case( "missing last name", () => describe( Execute( find( "Zelda", "", "zelda@example.com", "", "False" ) ) ) );
        Case( "create a person", () => describe( Execute( find( "Newton", "Upgradecheck", "newton@example.com", "(502) 555-0102", "False" ) ) ) );
        Case( "create a person in an existing family", () =>
        {
            var parent = AddPerson( "Paula", "Upgradecheck", "paula@example.com" );
            var run = Build( Action,
                Map( "FirstName", "kid", "LastName", "upgradecheck", "PersonAttribute", "@Person", "DefaultCampus", "@Campus", "FamilyAttribute", "@Family", "DOB", "@Born" ),
                Map( "Person:" + Rock.SystemGuid.FieldType.PERSON, null, "Campus:" + Rock.SystemGuid.FieldType.CAMPUS, null, "Family:" + Rock.SystemGuid.FieldType.PERSON, parent.PrimaryAlias.Guid.ToString(), "Born:" + Rock.SystemGuid.FieldType.DATE, RockDateTime.Today.AddDays( -3000 ).ToString( "yyyy-MM-dd" ) ) );
            describe( Execute( run ) );
            using ( var db = new RockContext() )
            {
                var family = new PersonService( db ).Get( parent.Id ).GetFamily( db );
                Out( "family", string.Join( ", ", family.Members.Select( m => m.Person.NickName + " " + m.GroupRole.Name ).OrderBy( m => m ) ) );
            }
        } );
        Case( "add person history", () =>
        {
            var person = AddPerson( "Hester", "Upgradecheck" );
            Execute( Build( "org.secc.Workflow.Person.PersonAddHistory",
                Map( "Person", "@Person", "Category", Rock.SystemGuid.Category.HISTORY_PERSON_DEMOGRAPHIC_CHANGES, "Caption", "Caption {{ 'x' | Upcase }}", "Verb", "checked", "Summary", "Summary for {{ Workflow.Name }}" ),
                Map( "Person:" + Rock.SystemGuid.FieldType.PERSON, person.PrimaryAlias.Guid.ToString() ) ) );
            using ( var db = new RockContext() )
            {
                foreach ( var h in new HistoryService( db ).Queryable().Where( h => h.EntityId == person.Id && h.Caption == "Caption X" ).ToList() )
                {
                    Out( "history", string.Join( " | ", h.Verb, h.ChangeType, h.ValueName, h.NewValue, h.Category.Name, h.RelatedEntityType == null ? "" : h.RelatedEntityType.Name ) );
                }
            }
        } );
    }

    private void SmsCases()
    {
        Action<string, string, string> send = ( to, message, saveHistory ) => WithCapturedMessages( () =>
        {
            Save( new SystemPhoneNumber { Name = "Upgrade check", Number = "+15025550100", IsActive = true, IsSmsEnabled = true } );
            var person = AddPerson( "Tess", "Upgradecheck", null, "5025550103" );
            SystemPhoneNumberCache.Clear();
            Execute( Build( "RockWeb.Plugins.org_secc.Communication.SendSms",
                Map( "From", "5025550100", "To", to, "Message", message, "SaveCommunicationHistory", saveHistory ),
                Map( "Person:" + Rock.SystemGuid.FieldType.PERSON, person.PrimaryAlias.Guid.ToString() ) ) );
            using ( var db = new RockContext() )
            {
                Out( "communications saved", new CommunicationRecipientService( db ).Queryable().Count( r => r.PersonAlias.PersonId == person.Id ) );
            }
        } );
        Case( "SMS to a number", () => send( "(502) 555-0104", "Hi {{ 'there' | Upcase }}", "False" ) );
        Case( "SMS to a person", () => send( "@Person", "Hi {{ Person.NickName }}", "False" ) );
        Case( "SMS to a person, saved", () => send( "@Person", "Hi {{ Person.NickName }}", "True" ) );
    }

    private static RegistrationTemplate AddTemplate()
    {
        return Save( new RegistrationTemplate { Name = "Upgrade check", Description = "", IsActive = true, GroupTypeId = null, SetCostOnInstance = false, Cost = 100 } );
    }

    private void DiscountCodeCases()
    {
        Action<string, string> generate = ( type, amount ) =>
        {
            var template = AddTemplate();
            var code = Execute( Build( "org.secc.Workflow.Registrations.GenerateDiscountCode",
                Map( "RegistrationTemplate", template.Guid.ToString(), "DiscountCodeLength", "6", "DiscountCodePrefix", "{{ 'up' | Upcase }}-", "DiscountType", type, "DiscountAmount", amount,
                    "MaximumUsage", "5", "MaximumRegistrants", "2", "MinimumRegistrants", "1", "EffectiveDates", "@Dates", "DiscountCodeAttribute", "@Code" ),
                Map( "Code", null, "Dates:" + Rock.SystemGuid.FieldType.DATE_RANGE, "2035-01-01,2035-02-01" ) ) ).Value( "Code" );
            Out( "code", System.Text.RegularExpressions.Regex.Replace( code ?? "", "[0-9A-F]", "#" ) );
            using ( var db = new RockContext() )
            {
                var d = new RegistrationTemplateDiscountService( db ).Queryable().First( x => x.RegistrationTemplateId == template.Id );
                Out( "saved", string.Join( " | ", d.Code == code, Money( d.DiscountPercentage ), Money( d.DiscountAmount ), "max uses " + d.MaxUsage, "max " + d.MaxRegistrants, "min " + d.MinRegistrants, d.StartDate, d.EndDate ) );
            }
        };
        Case( "generate a percent discount code", () => generate( "Percent", "25" ) );
        Case( "generate an amount discount code", () => generate( "Amount", "12.50" ) );
        Case( "update a discount code and past registrations", () =>
        {
            var template = AddTemplate();
            var instance = Save( new RegistrationInstance { Name = "Upgrade check", RegistrationTemplateId = template.Id, IsActive = true } );
            Save( new RegistrationTemplateDiscount { RegistrationTemplateId = template.Id, Code = "OLD", DiscountPercentage = 0.1m } );
            var registration = Save( new Registration { RegistrationInstanceId = instance.Id, FirstName = "A", LastName = "B", ConfirmationEmail = "a@example.com", DiscountCode = "OLD", DiscountPercentage = 0.1m } );
            Execute( Build( "Rock.Workflow.Action.UpdateDiscountCodeWithAttribute", Map( "RegistrationTemplate", template.Guid.ToString(), "DiscountCode", "OLD", "DiscountType", "Amount", "DiscountAmount", "30", "UpdatePastRegistrations", "True" ) ) );
            using ( var db = new RockContext() )
            {
                var d = new RegistrationTemplateDiscountService( db ).Queryable().First( x => x.RegistrationTemplateId == template.Id );
                var r = new RegistrationService( db ).Get( registration.Id );
                Out( "discount", Money( d.DiscountPercentage ) + " | " + Money( d.DiscountAmount ) );
                Out( "registration", Money( r.DiscountPercentage ) + " | " + Money( r.DiscountAmount ) );
            }
        } );
    }

    private void RegistrationStateCases()
    {
        Func<RegistrationTemplate, int, Dictionary<string, object>> state = ( template, count ) => new Dictionary<string, object>
        {
            { "RegistrationInstance", new RegistrationInstance { RegistrationTemplate = template, RegistrationTemplateId = template.Id } },
            { "RegistrationInfo", new RegistrationInfo { Registrants = Enumerable.Range( 0, count ).Select( i => new RegistrantInfo() ).ToList() } }
        };
        Action<string, int, RegistrationTemplateDiscount> apply = ( code, count, discount ) =>
        {
            var template = AddTemplate();
            discount.RegistrationTemplateId = template.Id;
            discount.Code = "SAVE10";
            Save( discount );
            var entity = state( template, count );
            Execute( Build( "org.secc.Workflow.Registrations.AutoApplyDiscountCode", Map( "DiscountCode", code ) ), entity );
            var info = ( RegistrationInfo ) entity["RegistrationInfo"];
            Out( "state", string.Join( " | ", info.DiscountCode, Money( info.DiscountPercentage ), Money( info.DiscountAmount ), "applies " + string.Join( ",", info.Registrants.Select( r => r.DiscountApplies ) ) ) );
        };
        Case( "apply a discount code", () => apply( "save10", 2, new RegistrationTemplateDiscount { DiscountPercentage = 0.1m } ) );
        Case( "apply an unknown discount code", () => apply( "NOPE", 1, new RegistrationTemplateDiscount { DiscountPercentage = 0.1m } ) );
        Case( "apply an expired discount code", () => apply( "SAVE10", 1, new RegistrationTemplateDiscount { DiscountAmount = 5, EndDate = new DateTime( 2020, 1, 1 ) } ) );
        Case( "apply a code with too few registrants", () => apply( "SAVE10", 1, new RegistrationTemplateDiscount { DiscountAmount = 5, MinRegistrants = 3 } ) );
        Case( "apply a code limited to two registrants", () => apply( "SAVE10", 3, new RegistrationTemplateDiscount { DiscountAmount = 5, MaxRegistrants = 2 } ) );
        Case( "set attribute from a registrant field", () =>
        {
            var template = AddTemplate();
            var field = AddAttribute( typeof( RegistrationRegistrant ), "ShirtSize", Rock.SystemGuid.FieldType.TEXT, "RegistrationTemplateId", template.Id.ToString() );
            var form = Save( new RegistrationTemplateForm { Name = "Form", RegistrationTemplateId = template.Id } );
            var formField = Save( new RegistrationTemplateFormField { RegistrationTemplateFormId = form.Id, AttributeId = field.Id, FieldSource = RegistrationFieldSource.RegistrantAttribute } );
            formField.Attribute = new Rock.Model.Attribute { Key = field.Key };
            form.Fields.Add( formField );
            template.Forms.Add( form );
            var entity = state( template, 2 );
            ( ( RegistrationInfo ) entity["RegistrationInfo"] ).Registrants[1].FieldValues.Add( formField.Id, new FieldValueObject( formField, "Large" ) );
            Out( "Size", Execute( Build( "org.secc.Workflow.Registrations.SetAttributeFromRegistrantField", Map( "WorkflowAttribute", "@Size", "FieldKey", "ShirtSize", "RegistrantIndex", "1" ), Map( "Size", null ) ), entity ).Value( "Size" ) );
        } );
    }

    private void MatrixCases()
    {
        const string Matrix = "F16FC460-DC1E-4821-9012-5F21F974C677";
        Func<Guid?, string> rows = guid =>
        {
            using ( var db = new RockContext() )
            {
                var matrix = guid.HasValue ? new AttributeMatrixService( db ).Get( guid.Value ) : null;
                return matrix == null ? "(no matrix)" : string.Join( " / ", matrix.AttributeMatrixItems.ToList().Select( i =>
                {
                    i.LoadAttributes( db );
                    return i.GetAttributeValue( "Color" ) + "," + i.GetAttributeValue( "Size" );
                } ).OrderBy( r => r ) );
            }
        };
        Func<string> addTemplate = () =>
        {
            var template = Save( new AttributeMatrixTemplate { Name = "Upgrade check", IsActive = true } );
            foreach ( var key in new[] { "Color", "Size" } )
            {
                AddAttribute( typeof( AttributeMatrixItem ), key, Rock.SystemGuid.FieldType.TEXT, "AttributeMatrixTemplateId", template.Id.ToString() );
            }

            return template.Id.ToString();
        };
        Func<string, AttributeMatrix> addMatrix = templateId =>
        {
            var matrix = Save( new AttributeMatrix { AttributeMatrixTemplateId = templateId.AsInteger() } );
            foreach ( var color in new[] { "Red", "Blue" } )
            {
                var item = Save( new AttributeMatrixItem { AttributeMatrixId = matrix.Id } );
                using ( var db = new RockContext() )
                {
                    item = new AttributeMatrixItemService( db ).Get( item.Id );
                    item.LoadAttributes( db );
                    item.SetAttributeValue( "Color", color );
                    item.SetAttributeValue( "Size", "M" );
                    item.SaveAttributeValues( db );
                }
            }

            return matrix;
        };
        Func<AttributeMatrix, string, Guid> itemGuid = ( matrix, color ) =>
        {
            using ( var db = new RockContext() )
            {
                return new AttributeMatrixItemService( db ).Queryable().Where( i => i.AttributeMatrixId == matrix.Id ).ToList().First( i =>
                {
                    i.LoadAttributes( db );
                    return i.GetAttributeValue( "Color" ) == color;
                } ).Guid;
            }
        };

        Case( "add a row to an existing matrix", () =>
        {
            var matrix = addMatrix( addTemplate() );
            Execute( Build( "org.secc.Workflow.WorkflowAttributes.AddAttributeMatrixRow", Map( "AttributeMatrix", "@Matrix", "ItemAttributes", "Color^{{ Workflow.Name }}|Size^L" ), Map( "Matrix:" + Matrix, matrix.Guid.ToString() ) ) );
            Out( "rows", rows( matrix.Guid ) );
        } );
        Case( "add a row to a new matrix", () =>
        {
            var templateId = addTemplate();
            var run = Build( "org.secc.Workflow.WorkflowAttributes.AddAttributeMatrixRow", Map( "AttributeMatrix", "@Matrix", "ItemAttributes", "Color^Pink|Size^S" ), Map( "Matrix:" + Matrix, null ) );
            Save( new AttributeQualifier { AttributeId = run.Attributes["Matrix"].Id, Key = "attributematrixtemplate", Value = templateId } );
            AttributeCache.Remove( run.Attributes["Matrix"].Id );
            Out( "rows", rows( Execute( run ).Value( "Matrix" ).AsGuidOrNull() ) );
        } );
        Case( "update a matrix row", () =>
        {
            var matrix = addMatrix( addTemplate() );
            Execute( Build( "org.secc.Workflow.WorkflowAttributes.AttributeMatrixUpdateRow", Map( "AttributeMatrix", "@Matrix", "ItemGuid", itemGuid( matrix, "Red" ).ToString(), "ItemAttributes", "Size^XL" ), Map( "Matrix:" + Matrix, matrix.Guid.ToString() ) ) );
            Out( "rows", rows( matrix.Guid ) );
        } );
        Case( "delete a matrix row", () =>
        {
            var matrix = addMatrix( addTemplate() );
            Execute( Build( "org.secc.Workflow.WorkflowAttributes.AttributeMatrixDeleteRow", Map( "AttributeMatrix", "@Matrix", "ItemGuid", itemGuid( matrix, "Red" ).ToString() ), Map( "Matrix:" + Matrix, matrix.Guid.ToString() ) ) );
            Out( "rows", rows( matrix.Guid ) );
        } );
        Case( "copy a matrix", () =>
        {
            var matrix = addMatrix( addTemplate() );
            var run = Execute( Build( "org.secc.Workflow.WorkflowAttributes.AttributeMatrixCopy", Map( "SourceAttributeMatrix", "@From", "TargetAttributeMatrix", "@To" ), Map( "From:" + Matrix, matrix.Guid.ToString(), "To:" + Matrix, null ) ) );
            Out( "is a copy", run.Value( "To" ).AsGuid() != matrix.Guid );
            Out( "rows", rows( run.Value( "To" ).AsGuidOrNull() ) );
        } );
    }

    private void WorkflowCases()
    {
        const string SetValueAction = "org.secc.Workflow.Registrations.SetAttributeValue";
        Func<ActionRun> target = () => Build( SetValueAction, Map( "Attribute", "@Color", "Value", "processed" ), Map( "Color", "Red", "Copied", null ) );
        Func<ActionRun, string> saved = run =>
        {
            using ( var db = new RockContext() )
            {
                var workflow = new WorkflowService( db ).Get( run.Workflow.Id );
                workflow.LoadAttributes( db );
                return string.Join( " | ", workflow.Status, "completed " + workflow.CompletedDateTime.HasValue, "Color " + workflow.GetAttributeValue( "Color" ), "Copied " + workflow.GetAttributeValue( "Copied" ),
                    "activities " + workflow.Activities.Count + ", open " + workflow.Activities.Count( a => a.CompletedDateTime == null ) );
            }
        };

        Case( "copy attributes from another workflow", () =>
        {
            var other = target();
            Execute( Build( "org.secc.Workflow.WorkflowAttributes.CopyAttributesFromWorkflow", Map( "SourceWorkflowReference", other.Workflow.Guid.ToString(), "TargetWorkflowReference", other.Workflow.Id.ToString(), "WorkflowAttributeKey", "Color^Copied|Missing^Copied" ) ) );
            Out( "saved", saved( other ) );
        } );
        Case( "activate a workflow with Lava", () =>
        {
            var other = target();
            var run = Execute( Build( "org.secc.Workflow.WorkflowControl.ActivateWorkflowWithLava",
                Map( "WorkflowName", "Started by check", "WorkflowType", WorkflowTypeCache.Get( other.Workflow.WorkflowTypeId ).Guid.ToString(), "WorkflowAttributeKey", "Mine^Copied|Unknown^Copied", "WorkflowAttribute", "@Started" ),
                Map( "Mine", "from parent", "Started:" + Rock.SystemGuid.FieldType.WORKFLOW, null ) ) );
            Out( "attribute set", run.Value( "Started" ).AsGuidOrNull().HasValue );
            using ( var db = new RockContext() )
            {
                foreach ( var workflow in new WorkflowService( db ).Queryable().Where( w => w.Name == "Started by check" ).ToList() )
                {
                    Out( "started", saved( new ActionRun { Workflow = workflow } ) );
                }
            }
        } );
        Case( "process another workflow", () =>
        {
            var other = target();
            Execute( Build( "org.secc.Workflow.WorkflowControl.ProcessWorkflow", Map( "WorkflowReference", other.Workflow.Guid.ToString() ) ) );
            Out( "saved", saved( other ) );
        } );
        Case( "reactivate an activity", () =>
        {
            var run = Build( "org.secc.Workflow.WorkflowControl.ReActivateActivity", Map( "ActivityId", "{{ Activity.Id }}" ) );
            run.Workflow.Activities.First().CompletedDateTime = RockDateTime.Now;
            run.Db.SaveChanges();
            Execute( run );
            Out( "open", run.Workflow.Activities.First().CompletedDateTime == null );
        } );
        foreach ( var completed in new[] { true, false } )
        {
            var isCompleted = completed;
            Case( completed ? "reopen a completed workflow" : "reopen a workflow that is still open", () =>
            {
                var other = target();
                if ( isCompleted )
                {
                    other.Workflow.MarkComplete();
                    other.Db.SaveChanges();
                }

                var activityType = WorkflowTypeCache.Get( other.Workflow.WorkflowTypeId ).ActivityTypes.First();
                var run = Execute( Build( "org.secc.Workflow.WorkflowControl.ReopenWorkflow",
                    Map( "WorkflowReference", other.Workflow.Id.ToString(), "ActivityType", activityType.Guid.ToString(), "OnlyActivateIfReopened", "True", "ReopenedAttribute", "@Reopened", "ProcessWorkflow", "False" ), Map( "Reopened", null ) ) );
                Out( "Reopened", run.Value( "Reopened" ) );
                Out( "saved", saved( other ) );
            } );
        }
    }

    private void ConnectionCases()
    {
        Func<ConnectionRequest> addRequest = () =>
        {
            var person = AddPerson( "Connie", "Upgradecheck" );
            var type = Save( new ConnectionType { Name = "Upgrade check", IsActive = true } );
            var status = Save( new ConnectionStatus { Name = "New", IsActive = true, ConnectionTypeId = type.Id } );
            var opportunity = Save( new ConnectionOpportunity { Name = "Upgrade check", PublicName = "Upgrade check", IsActive = true, ConnectionTypeId = type.Id } );
            return Save( new ConnectionRequest { ConnectionTypeId = type.Id, ConnectionOpportunityId = opportunity.Id, ConnectionStatusId = status.Id, PersonAliasId = person.PrimaryAliasId.Value } );
        };
        Action<int> describe = id =>
        {
            using ( var db = new RockContext() )
            {
                var r = new ConnectionRequestService( db ).Get( id );
                Out( "request", string.Join( " | ", r.AssignedGroup == null ? "(no group)" : r.AssignedGroup.Name, r.AssignedGroupMemberRoleId.HasValue, r.AssignedGroupMemberStatus, r.AssignedGroupMemberAttributeValues ) );
            }
        };
        Case( "set a connection request's group", () =>
        {
            var request = addRequest();
            var groupType = GroupTypeCache.Get( Rock.SystemGuid.GroupType.GROUPTYPE_SMALL_GROUP.AsGuid() );
            var group = Save( new Rock.Model.Group { Name = "Upgrade check group", GroupTypeId = groupType.Id, IsActive = true } );
            Execute( Build( "Rock.Workflow.Action.SetConnectionRequestGroup", Map( "ConnectionRequestAttribute", "@Request", "GroupAndRoleAttribute", "@Group", "GroupStatus", "2" ),
                Map( "Request", request.Guid.ToString(), "Group", string.Join( "|", groupType.Guid, group.Guid, groupType.Roles.First().Guid ) ) ) );
            describe( request.Id );
        } );
        Case( "set a connection request's member attributes", () =>
        {
            var request = addRequest();
            Execute( Build( "Rock.Workflow.Action.SetConnectionAttributeValue", Map( "ConnectionRequestAttribute", "@Request", "AttributeValues", "Shirt^{{ Workflow.Name }}|Team^Blue" ), Map( "Request", request.Guid.ToString() ) ) );
            describe( request.Id );
        } );
    }

    private void OtherCases()
    {
        Case( "next start date of a schedule", () =>
        {
            var schedule = Save( new Schedule { Name = "Upgrade check", iCalendarContent = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nDTSTART:20200101T093000\r\nDTEND:20200101T103000\r\nRRULE:FREQ=DAILY\r\nEND:VEVENT\r\nEND:VCALENDAR" } );
            var next = Execute( Build( "org.secc.Workflow.Schedule.ScheduleNextStartDate", Map( "ScheduleAttribute", "@Schedule", "DateTimeAttribute", "@Next" ), Map( "Schedule", schedule.Guid.ToString(), "Next", null ) ) ).Value( "Next" ).AsDateTime();
            Out( "within a day", next > RockDateTime.Now && next <= RockDateTime.Now.AddDays( 1 ) );
            Out( "time", next.HasValue ? next.Value.ToString( "HH:mm:ss" ) : "(none)" );
        } );
        Case( "save a file from Base64", () =>
        {
            var type = Save( new BinaryFileType { Name = "Upgrade check", StorageEntityTypeId = EntityTypeCache.Get( "Rock.Storage.Provider.Database" ).Id, CacheControlHeaderSettings = "{}" } );
            var guid = Execute( Build( "org.secc.Workflow.WorkflowAttributes.BinaryFileFromBase64String",
                Map( "FileName", "check.txt", "MimeType", "text/plain", "BinaryFileType", "@Type", "Base64String", "@Data", "BinaryFile", "@File" ),
                Map( "Type", type.Guid.ToString(), "Data", Convert.ToBase64String( Encoding.UTF8.GetBytes( "file body" ) ), "File", null ) ) ).Value( "File" );
            using ( var db = new RockContext() )
            {
                var file = new BinaryFileService( db ).Get( guid.AsGuid() );
                Out( "file", file == null ? "(none)" : string.Join( " | ", file.FileName, file.MimeType, file.IsTemporary, file.ContentsToString() ) );
            }
        } );
        Case( "save a file from bad Base64", () => Execute( Build( "org.secc.Workflow.WorkflowAttributes.BinaryFileFromBase64String", Map( "FileName", "check.txt", "MimeType", "text/plain", "BinaryFileType", "@Type", "Base64String", "@Data", "BinaryFile", "@File" ),
            Map( "Type", Guid.Empty.ToString(), "Data", "not base64!", "File", null ) ) ) );
    }
</script>
