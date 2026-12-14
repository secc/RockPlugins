using Rock;
using Rock.Data;
using Rock.Lava;
using Rock.Model;

namespace org.secc.Mapping
{
    public class Destination
    {
        [LavaVisible]
        public int? EntityId { get; set; }
        private string _address = "";
        public string Address
        {
            get
            {
                if ( _address.IsNullOrWhiteSpace() )
                {
                    RockContext rockContext = new RockContext();
                    LocationService locationService = new LocationService( rockContext );
                    var location = locationService.Get( LocationId ?? 0 );

                    if ( location != null )
                    {
                        _address = location.FormattedAddress;
                    }
                }
                return _address;
            }
            set
            {
                _address = value;
            }
        }
        public int? LocationId { get; set; }

        /// <summary>
        /// Optional coordinates for the destination. When set, Azure Maps doesn't need to geocode
        /// the address before calculating the route.
        /// </summary>
        public double? Latitude { get; set; }
        public double? Longitude { get; set; }

        public double TravelDistance { get; set; }
        public double TravelDuration { get; set; }
        public bool IsCalculated { get; set; } = false;
    }
}