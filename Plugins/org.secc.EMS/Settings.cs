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
using System.Collections.Generic;
using System.Configuration;
using Rock.Web.Cache;

namespace org.secc.EMS
{
    public static class Settings
    {
        /// <summary>
        /// Key of the "EMS API URL" global attribute (created by migration 1).
        /// </summary>
        public const string ApiUrlAttributeKey = "EMSApiUrl";

        /// <summary>
        /// Guid of the "EMS API URL" global attribute.
        /// </summary>
        public const string ApiUrlAttributeGuid = "8F0546F5-BB0E-4661-A3C8-8E29B92D2B4A";

        public static string UserName { get => ConfigurationManager.AppSettings["EmsUser"]; }
        public static string Password { get => ConfigurationManager.AppSettings["EmsPassword"]; }

        /// <summary>
        /// The EMS SOAP API address from the "EMS API URL" global attribute. Blank means use the
        /// ServiceSoap endpoint address in web.config.
        /// </summary>
        public static string ApiUrl { get => GlobalAttributesCache.Get().GetValue( ApiUrlAttributeKey ); }

        public static List<string> HVAC_enabled_booking_status_ids { get => new List<string> { "1" }; }

        public static List<string> Default_web_event_status_ids { get => new List<string> { "1" }; }

    }
}
