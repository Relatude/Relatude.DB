using Relatude.DB.Nodes;
namespace Relatude.DB.Web.Models;

[Relation(Id = "a13c40ca-0b35-9da2-2faa-ae82164715b5", DisallowCircularReferences = true)]
public class RTree : OneToMany<IPage, IPage> {
    public class Parent : One { }
    public class Children : Many { }
}

