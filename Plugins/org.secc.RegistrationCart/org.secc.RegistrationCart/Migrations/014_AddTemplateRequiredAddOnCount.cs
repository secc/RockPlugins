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
using Rock.Plugin;

namespace org.secc.RegistrationCart.Migrations
{
    /// <summary>
    /// Adds TemplateSetting.RequiredAddOnCount: how many of the template's fee items each
    /// camper must choose (Southeast Kids camps: exactly 3 track times). Null = no rule, which
    /// is what every template starts with; staff set the number in the cart's settings.
    /// </summary>
    [MigrationNumber( 14, "1.16.0" )]
    public class AddTemplateRequiredAddOnCount : Migration
    {
        public override void Up()
        {
            Sql( @"
                IF COL_LENGTH('dbo._org_secc_RegistrationCart_TemplateSetting', 'RequiredAddOnCount') IS NULL
                BEGIN
                    ALTER TABLE [dbo].[_org_secc_RegistrationCart_TemplateSetting]
                        ADD [RequiredAddOnCount] [int] NULL;
                END" );
        }

        public override void Down()
        {
            Sql( @"
                IF COL_LENGTH('dbo._org_secc_RegistrationCart_TemplateSetting', 'RequiredAddOnCount') IS NOT NULL
                BEGIN
                    ALTER TABLE [dbo].[_org_secc_RegistrationCart_TemplateSetting] DROP COLUMN [RequiredAddOnCount];
                END" );
        }
    }
}
