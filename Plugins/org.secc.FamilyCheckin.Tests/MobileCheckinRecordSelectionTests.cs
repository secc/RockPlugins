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

using org.secc.FamilyCheckin.Cache;
using org.secc.FamilyCheckin.Model;

using Xunit;

namespace org.secc.FamilyCheckin.Tests
{
    /// <summary>
    /// ROCK-9645: which mobile check-in record belongs to an attendance when several share it.
    /// </summary>
    public class MobileCheckinRecordSelectionTests
    {
        private static MobileCheckinRecordCache Record( int id, MobileCheckinStatus status, params int[] attendanceIds )
        {
            return new MobileCheckinRecordCache { Id = id, Status = status, AttendanceIds = new List<int>( attendanceIds ) };
        }

        [Fact]
        public void ActiveRecordWinsOverCanceledRecordsThatShareTheAttendance()
        {
            var records = new[]
            {
                Record( 1, MobileCheckinStatus.Canceled, 10, 11 ),
                Record( 2, MobileCheckinStatus.Canceled, 10, 11 ),
                Record( 3, MobileCheckinStatus.Active, 10, 11 )
            };

            Assert.Equal( 3, MobileCheckinRecordCache.SelectForAttendance( records, 10 ).Id );
        }

        [Fact]
        public void ActiveRecordWinsWhateverTheOrder()
        {
            var records = new[]
            {
                Record( 3, MobileCheckinStatus.Canceled, 10 ),
                Record( 2, MobileCheckinStatus.Active, 10 ),
                Record( 1, MobileCheckinStatus.Complete, 10 )
            };

            Assert.Equal( 2, MobileCheckinRecordCache.SelectForAttendance( records, 10 ).Id );
        }

        [Fact]
        public void NewestActiveRecordWinsWhenSeveralAreActive()
        {
            var records = new[]
            {
                Record( 1, MobileCheckinStatus.Active, 10 ),
                Record( 2, MobileCheckinStatus.Active, 10 ),
                Record( 3, MobileCheckinStatus.Canceled, 10 )
            };

            Assert.Equal( 2, MobileCheckinRecordCache.SelectForAttendance( records, 10 ).Id );
        }

        [Fact]
        public void NewestRecordWinsWhenNoneIsActive()
        {
            var records = new[]
            {
                Record( 1, MobileCheckinStatus.Canceled, 10 ),
                Record( 2, MobileCheckinStatus.Complete, 10 )
            };

            Assert.Equal( 2, MobileCheckinRecordCache.SelectForAttendance( records, 10 ).Id );
        }

        [Fact]
        public void RecordsForOtherAttendancesAreIgnored()
        {
            var records = new[] { Record( 1, MobileCheckinStatus.Active, 20 ) };

            Assert.Null( MobileCheckinRecordCache.SelectForAttendance( records, 10 ) );
        }

        [Theory]
        [InlineData( MobileCheckinStatus.Active, 5, false )]
        [InlineData( MobileCheckinStatus.Active, -5, true )]
        [InlineData( MobileCheckinStatus.Canceled, 5, true )]
        [InlineData( MobileCheckinStatus.Complete, -5, false )]
        public void CancelIsAvailableOnlyWhenItWouldNotBeRefused( MobileCheckinStatus status, int holdMinutes, bool expected )
        {
            var record = Record( 1, status, 10 );
            record.ReservedUntilDateTime = Rock.RockDateTime.Now.AddMinutes( holdMinutes );

            Assert.Equal( expected, MobileCheckinRecordCache.CanCancelAttendance( new[] { record }, 10 ) );
        }

        [Fact]
        public void HoldOnTheActiveRecordBlocksCancelEvenWithACanceledRecord()
        {
            var active = Record( 2, MobileCheckinStatus.Active, 10 );
            active.ReservedUntilDateTime = Rock.RockDateTime.Now.AddMinutes( 5 );
            var records = new[] { Record( 1, MobileCheckinStatus.Canceled, 10 ), active };

            Assert.False( MobileCheckinRecordCache.CanCancelAttendance( records, 10 ) );
        }

        [Fact]
        public void CancelIsAvailableWithoutARecordOrAHold()
        {
            Assert.True( MobileCheckinRecordCache.CanCancelAttendance( new MobileCheckinRecordCache[0], 10 ) );
            Assert.True( MobileCheckinRecordCache.CanCancelAttendance( new[] { Record( 1, MobileCheckinStatus.Active, 10 ) }, 10 ) );
        }
    }
}
