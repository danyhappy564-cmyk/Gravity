// SPT 5.0 renamed SPT.* to SPTushonka.*. The shared 4.1 sources keep their "using SPT.…;" lines:
// these empty namespaces make those lines valid, and the global usings bring in the 5.0 types.
global using SPTushonka.Reflection.Patching;
global using SPTushonka.Common.Http;
// ToManagedList/ToIl2CppList, Task AsManaged/ToIl2Cpp (SPT 5.0 helpers, kb 11.12)
global using SPTushonka.Reflection.Il2Cpp;

namespace SPT.Reflection.Patching { }
namespace SPT.Common.Http { }
