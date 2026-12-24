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
using System.Data.Entity;
using System.Linq;
using System.Runtime.Serialization;
using org.secc.FamilyCheckin.Model;
using Rock;
using Rock.Data;
using Rock.Model;

namespace org.secc.FamilyCheckin.Cache
{
    [Serializable]
    [DataContract]
    public class MobileCheckinRecordCache : CheckinCache<MobileCheckinRecordCache>
    {
        #region Properties
        [DataMember]
        public int Id { get; set; }

        [DataMember]
        public Guid Guid { get; set; }

        [DataMember]
        public string AccessKey { get; set; }

        [DataMember]
        public string UserName { get; set; }

        [DataMember]
        public int FamilyGroupId { get; set; }

        [DataMember]
        public string SerializedCheckInState { get; set; }

        [DataMember]
        public DateTime? CreatedDateTime { get; set; }

        [DataMember]
        public DateTime? ReservedUntilDateTime { get; set; }

        [DataMember]
        public DateTime? ExpirationDateTime { get; set; }

        [DataMember]
        public MobileCheckinStatus Status { get; set; }

        [DataMember]
        public bool? IsDirty { get; set; }

        [DataMember]
        public List<int> AttendanceIds { get; set; }

        [DataMember]
        public int CampusId { get; set; }
        #endregion

        #region Methods
        public List<Attendance> GetAttendances( RockContext rockContext )
        {
            AttendanceService attendanceService = new AttendanceService( rockContext );
            return attendanceService.Queryable().Where( a => AttendanceIds.Contains( a.Id ) ).ToList();
        }

        private void SetFromEntity( MobileCheckinRecord record )
        {
            Id = record.Id;
            Guid = record.Guid;
            AccessKey = record.AccessKey;
            UserName = record.UserName;
            FamilyGroupId = record.FamilyGroupId;
            ReservedUntilDateTime = record.ReservedUntilDateTime;
            ExpirationDateTime = record.ExpirationDateTime;
            CreatedDateTime = record.CreatedDateTime;
            SerializedCheckInState = record.SerializedCheckInState;
            Status = record.Status;
            IsDirty = record.IsDirty;
            AttendanceIds = record.Attendances.Select( a => a.Id ).ToList();
            CampusId = record.CampusId;
        }

        /// <summary>
        /// Whether the family's reservation hold is still running.
        /// </summary>
        private bool IsHeld()
        {
            return ReservedUntilDateTime.HasValue && ReservedUntilDateTime.Value > Rock.RockDateTime.Now;
        }

        public MobileCheckinRecord GetEntity( RockContext rockContext )
        {
            MobileCheckinRecordService mobileCheckinRecordService = new MobileCheckinRecordService( rockContext );
            return mobileCheckinRecordService.Get( Id );
        }
        #endregion

        #region Static Methods
        /// <summary>
        /// Gets the mobile check-in record for an attendance: the active one if there is one, otherwise
        /// the newest. Reads the records from the database and refreshes the cache, because a check-in that
        /// was just made isn't cached until its labels are created. Use it for one attendance, not for each
        /// row of a list.
        /// </summary>
        public static MobileCheckinRecordCache GetByAttendanceId( int id )
        {
            List<int> recordIds;
            using ( RockContext rockContext = new RockContext() )
            {
                recordIds = new MobileCheckinRecordService( rockContext )
                    .Queryable().AsNoTracking()
                    .Where( r => r.CreatedDateTime >= Rock.RockDateTime.Today )
                    .Where( r => r.Attendances.Any( a => a.Id == id ) )
                    .Select( r => r.Id )
                    .ToList();
            }

            var records = recordIds.Select( r => Update( r ) ).Where( r => r != null );
            return SelectForAttendance( records, id );
        }

        /// <summary>
        /// Picks the record for an attendance. When a family cancels a mobile check-in and makes the same
        /// one again, Rock reuses the attendance rows, so canceled records can share them with the active one.
        /// </summary>
        internal static MobileCheckinRecordCache SelectForAttendance( IEnumerable<MobileCheckinRecordCache> records, int attendanceId )
        {
            return records
                .Where( r => r.AttendanceIds.Contains( attendanceId ) )
                .OrderByDescending( r => r.Status == MobileCheckinStatus.Active )
                .ThenByDescending( r => r.Id )
                .FirstOrDefault();
        }

        /// <summary>
        /// Returns which of these mobile attendances can be canceled now without overriding a reservation
        /// hold. Reads the database once for the whole list.
        /// </summary>
        public static List<int> GetCancelableAttendanceIds( List<int> attendanceIds )
        {
            if ( !attendanceIds.Any() )
            {
                return new List<int>();
            }

            using ( RockContext rockContext = new RockContext() )
            {
                var records = new MobileCheckinRecordService( rockContext )
                    .Queryable().AsNoTracking()
                    .Where( r => r.CreatedDateTime >= Rock.RockDateTime.Today )
                    .Where( r => r.Attendances.Any( a => attendanceIds.Contains( a.Id ) ) )
                    .Select( r => new
                    {
                        r.Id,
                        r.Status,
                        r.ReservedUntilDateTime,
                        AttendanceIds = r.Attendances.Select( a => a.Id ).ToList()
                    } )
                    .ToList()
                    .Select( r => new MobileCheckinRecordCache
                    {
                        Id = r.Id,
                        Status = r.Status,
                        ReservedUntilDateTime = r.ReservedUntilDateTime,
                        AttendanceIds = r.AttendanceIds
                    } )
                    .ToList();

                return attendanceIds.Where( id => CanCancelAttendance( records, id ) ).ToList();
            }
        }

        /// <summary>
        /// Whether a mobile attendance can be canceled now. With no record, or only canceled ones, the
        /// attendance can be closed directly.
        /// </summary>
        internal static bool CanCancelAttendance( IEnumerable<MobileCheckinRecordCache> records, int attendanceId )
        {
            var record = SelectForAttendance( records, attendanceId );
            return record == null
                || record.Status == MobileCheckinStatus.Canceled
                || ( record.Status == MobileCheckinStatus.Active && !record.IsHeld() );
        }

        public static MobileCheckinRecordCache GetByAccessKey( string accessKey )
        {
            return All().Where( r => r.AccessKey == accessKey ).FirstOrDefault();
        }

        public static MobileCheckinRecordCache GetActiveByUserName( string userName )
        {
            return AllActive().Where( r => r.UserName == userName ).FirstOrDefault();
        }

        public static MobileCheckinRecordCache GetActiveByFamilyGroupId( int familyGroupId )
        {
            return AllActive().Where( r => r.FamilyGroupId == familyGroupId ).FirstOrDefault();
        }

        public static List<MobileCheckinRecordCache> AllActive()
        {
            return All()
                .Where( r => r.Status == MobileCheckinStatus.Active
                          && r.CreatedDateTime >= Rock.RockDateTime.Today )
                .ToList();
        }

        public static bool CancelReservation( MobileCheckinRecordCache record, bool cancelEvenIfNotExpired = false )
        {
            if ( record.Status != MobileCheckinStatus.Active )
            {
                //We can't cancel a mobile record that is not active.
                return false;
            }

            //Keeps us from accidentally pulling the rug out from under someone
            if ( !cancelEvenIfNotExpired && record.IsHeld() )
            {
                return false;
            }

            using ( RockContext rockContext = new RockContext() )
            {
                MobileCheckinRecordService mobileCheckinRecordService = new MobileCheckinRecordService( rockContext );
                AttendanceService attendanceService = new AttendanceService( rockContext );
                var mobileCheckinRecord = mobileCheckinRecordService.Get( record.Id );
                if ( mobileCheckinRecord == null || mobileCheckinRecord.Status != MobileCheckinStatus.Active )
                {
                    //The cached record is out of date: the check-in was completed or canceled after it was cached.
                    Update( record.Id );
                    return false;
                }

                var attendances = mobileCheckinRecord.Attendances.ToList();

                foreach ( var attendance in attendances )
                {
                    attendance.EndDateTime = Rock.RockDateTime.Now;
                    attendance.QualifierValueId = null;
                }

                mobileCheckinRecord.Status = MobileCheckinStatus.Canceled;

                rockContext.SaveChanges();
                attendances.ForEach( a => AttendanceCache.AddOrUpdate( a ) );
                Update( mobileCheckinRecord.Id );
            }

            return true;
        }

        public static MobileCheckinRecordCache Update( int id )
        {
            var record = LoadById( id );
            AddOrUpdate( QualifiedKey( id ), record, () => KeyFactory() );

            return record;
        }

        public static MobileCheckinRecordCache LoadById( int id )
        {
            MobileCheckinRecordService mobileCheckinRecordService = new MobileCheckinRecordService( new RockContext() );
            var record = mobileCheckinRecordService.Get( id );

            if ( record == null || record.CreatedDateTime < Rock.RockDateTime.Today )
            {
                return null;
            }

            var recordCache = new MobileCheckinRecordCache();
            recordCache.SetFromEntity( record );

            return recordCache;
        }

        public static List<MobileCheckinRecordCache> All()
        {
            var cachedKeys = AllKeys( () => KeyFactory() );

            var allValues = new List<MobileCheckinRecordCache>();
            foreach ( var key in cachedKeys )
            {
                var value = GetFromQualifiedKey( key );
                if ( value != null )
                {
                    allValues.Add( value );
                }
            }

            return allValues;
        }

        public static MobileCheckinRecordCache Get( int id )
        {
            return Get( id.ToString() );
        }

        public static MobileCheckinRecordCache GetFromQualifiedKey( string qualifiedKey )
        {
            return Get( qualifiedKey, () => ItemFactory( KeyFromQualifiedKey( qualifiedKey ) ), () => KeyFactory() );
        }

        public static MobileCheckinRecordCache Get( string key )
        {
            return Get( QualifiedKey( key ), () => ItemFactory( key ), () => KeyFactory() );
        }

        public static void Clear()
        {
            Clear( () => KeyFactory() );
        }

        #endregion

        #region Factories

        private static MobileCheckinRecordCache ItemFactory( string key )
        {
            return LoadById( key.AsInteger() );
        }

        private static List<string> KeyFactory()
        {
            return new MobileCheckinRecordService( new RockContext() )
                .Queryable().AsNoTracking()
                .Where( r => r.CreatedDateTime >= Rock.RockDateTime.Today )
                .Select( r => r.Id.ToString() )
                .ToList();
        }
        #endregion

        #region Verification
        public static void Verify( ref List<string> errors )
        {
            RockContext rockContext = new RockContext();
            MobileCheckinRecordService mobileCheckinRecordService = new MobileCheckinRecordService( rockContext );
            var mobileCheckinRecords = mobileCheckinRecordService.Queryable().Where( r => r.CreatedDateTime >= Rock.RockDateTime.Today ).ToList();
            var mcrCaches = All();

            if ( mobileCheckinRecords.Count != mcrCaches.Count )
            {
                var recordIds = mobileCheckinRecords.Select( r => r.Id );
                var cacheIds = mcrCaches.Select( r => r.Id );
                var missingCacheIds = recordIds.Except( cacheIds ).ToList();
                var extraCacheIds = cacheIds.Except( recordIds ).ToList();
                foreach ( var id in missingCacheIds )
                {
                    errors.Add( $"Warning: Mobile Check-in Record Cache missing from All(): {id}" );
                }

                foreach ( var id in extraCacheIds )
                {
                    errors.Add( $"Error: Extraneous Mobile Check-in Record Cache: {id}" );
                }
            }

            foreach ( var mobileCheckinRecord in mobileCheckinRecords )
            {
                var mcrCache = Get( mobileCheckinRecord.Id );
                if ( mcrCache == null )
                {
                    errors.Add( "Error: Mobile Checkin Record Cache missing for Mobile Checkin Record Id: " + mobileCheckinRecord.Id.ToString() );
                    continue;
                }

                if ( mobileCheckinRecord.FamilyGroupId != mcrCache.FamilyGroupId )
                {
                    errors.Add( $"Error: Mobile Checkin Record Cache (Id:{mobileCheckinRecord.Id}) Desync: FamilyGroupId - DB:{mobileCheckinRecord.FamilyGroupId} - Cache:{mcrCache.FamilyGroupId}" );
                }

                if ( mobileCheckinRecord.UserName != mcrCache.UserName )
                {
                    errors.Add( $"Error: Mobile Checkin Record Cache (Id:{mobileCheckinRecord.Id}) Desync: UserName - DB:{mobileCheckinRecord.UserName} - Cache:{mcrCache.UserName}" );
                }

                if ( mobileCheckinRecord.Attendances.Count != mcrCache.AttendanceIds.Count )
                {
                    errors.Add( $"Error: Mobile Checkin Record Cache (Id:{mobileCheckinRecord.Id}) Desync: Attendance Count - DB:{mobileCheckinRecord.Attendances.Count} - Cache:{mcrCache.AttendanceIds.Count}" );
                }

                if ( mobileCheckinRecord.AccessKey != mcrCache.AccessKey )
                {
                    errors.Add( $"Error: Mobile Checkin Record Cache (Id:{mobileCheckinRecord.Id}) Desync: AccessKey - DB:{mobileCheckinRecord.AccessKey} - Cache:{mcrCache.AccessKey}" );
                }

                if ( mobileCheckinRecord.CampusId != mcrCache.CampusId )
                {
                    errors.Add( $"Error: Mobile Checkin Record Cache (Id:{mobileCheckinRecord.Id}) Desync: CampusId - DB:{mobileCheckinRecord.CampusId} - Cache:{mcrCache.CampusId}" );
                }

                if ( mobileCheckinRecord.ReservedUntilDateTime != mcrCache.ReservedUntilDateTime )
                {
                    errors.Add( $"Error: Mobile Checkin Record Cache (Id:{mobileCheckinRecord.Id}) Desync: ReservedUntilDateTime - DB:{mobileCheckinRecord.ReservedUntilDateTime} - Cache:{mcrCache.ReservedUntilDateTime}" );
                }

                if ( mobileCheckinRecord.ExpirationDateTime != mcrCache.ExpirationDateTime )
                {
                    errors.Add( $"Error: Mobile Checkin Record Cache (Id:{mobileCheckinRecord.Id}) Desync: ExpirationDateTime - DB:{mobileCheckinRecord.ExpirationDateTime} - Cache:{mcrCache.ExpirationDateTime}" );
                }

                if ( mobileCheckinRecord.SerializedCheckInState != mcrCache.SerializedCheckInState )
                {
                    errors.Add( $"Error: Mobile Checkin Record Cache (Id:{mobileCheckinRecord.Id}) Desync: SerializedCheckInState - DB:{mobileCheckinRecord.SerializedCheckInState} - Cache:{mcrCache.SerializedCheckInState}" );
                }

                if ( mcrCache.SerializedCheckInState.IsNullOrWhiteSpace() )
                {
                    errors.Add( $"Info: Mobile Checkin Record Cache missing serialized check-in data. Id: {mobileCheckinRecord.Id}." );
                }
                //Todo Check Attendance Status
            }
        }

        #endregion
    }
}

