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
namespace org.secc.RecurringCommunications.Migrations
{
    using Rock.Plugin;

    /// <summary>
    /// Moves the SMS number from the SMS Phone Numbers defined type to Rock's system phone numbers. Rock 19 deletes that
    /// defined type, so this has to run on the older Rock version before the upgrade. Afterwards the saved numbers can't be
    /// matched, and a database that still has the original foreign key can't be upgraded at all.
    /// </summary>
    [MigrationNumber( 3, "1.16.0" )]
    public partial class UseSystemPhoneNumber : Migration
    {
        private const string TableName = "dbo._org_secc_RecurringCommunications_RecurringCommunication";

        public override void Up()
        {
            AddColumn( TableName, "SmsFromSystemPhoneNumberId", c => c.Int() );
            AddForeignKey( TableName, "SmsFromSystemPhoneNumberId", "dbo.SystemPhoneNumber" );
            AddIndex( TableName, "SmsFromSystemPhoneNumberId" );

            // Rock gave each system phone number the Guid of the defined value it came from.
            Sql( $@"
                UPDATE rc
                SET rc.[SmsFromSystemPhoneNumberId] = spn.[Id]
                FROM {TableName} rc
                INNER JOIN [DefinedValue] dv ON dv.[Id] = rc.[PhoneNumberValueId]
                INNER JOIN [SystemPhoneNumber] spn ON spn.[Guid] = dv.[Guid]" );

            DropForeignKey( TableName, "PhoneNumberValueId", "dbo.DefinedValue" );
            DropIndex( TableName, new[] { "PhoneNumberValueId" } );
            DropColumn( TableName, "PhoneNumberValueId" );
        }

        public override void Down()
        {
            // The defined type is gone in Rock 19, so the old column can't be filled again.
        }
    }
}
