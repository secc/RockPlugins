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

namespace org.secc.EMS.Migrations
{
    /// <summary>
    /// Adds the "EMS API URL" global attribute, blank by default. Blank keeps the ServiceSoap
    /// endpoint address in web.config, so deploying this changes nothing until someone sets it.
    /// </summary>
    [MigrationNumber( 1, "1.16.0" )]
    public class AddApiUrlSetting : Migration
    {
        public override void Up()
        {
            RockMigrationHelper.AddGlobalAttribute( Rock.SystemGuid.FieldType.TEXT, "", "", "EMS API URL",
                "Address of the EMS SOAP API that the EMS View Events block calls, ending in /emsapi/service.asmx. "
                + "Leave blank to use the ServiceSoap endpoint address in web.config. A change applies to every web server "
                + "within seconds, with no restart.",
                0, "", Settings.ApiUrlAttributeGuid, Settings.ApiUrlAttributeKey );
        }

        public override void Down()
        {
            RockMigrationHelper.DeleteAttribute( Settings.ApiUrlAttributeGuid );
        }
    }
}
