using org.secc.QRManager.Lava;
using Rock.Lava;

namespace org.secc.QRManger.Startup
{
    public partial class LoadCustomFilters : Rock.Utility.IRockOwinStartup
    {
        public int StartupOrder
        {
            get
            {
                return 0;
            }
        }
        public void OnStartup( global::Owin.IAppBuilder app )
        {
            LavaService.RegisterFilters( typeof( CustomFilters ) );
        }
    }
}
